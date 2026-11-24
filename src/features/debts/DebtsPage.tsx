import { Plus } from "lucide-react";
import { useRef, useState } from "react";
import { isAuthRedirect } from "../../api/client";
import { useArchiveDebt, useDebts, useRestoreDebt } from "../../api/balanceQueries";
import type { ReconcileTarget } from "../../api/balanceQueries";
import type { Debt } from "../../api/types";
import { ArchivedDrawer } from "../../ui/ArchivedDrawer";
import { ConfirmDialog } from "../../ui/ConfirmDialog";
import { Button } from "../../ui/Button";
import { EmptyState } from "../../ui/EmptyState";
import { ListRow } from "../../ui/ListRow";
import { PageHeader } from "../../ui/PageHeader";
import { ProgressBar } from "../../ui/ProgressBar";
import { Section } from "../../ui/Section";
import { SearchField, usePageQuery } from "../../ui/SearchField";
import { StatRow } from "../../ui/Stat";
import { showMutationError } from "../../ui/mutationError";
import { useToast } from "../../ui/Toast";
import { ReconcileSheet } from "../accounts/ReconcileSheet";
import { filterByName } from "../goals/goals";
import { DebtDetailSheet, type DebtAction } from "./DebtDetailSheet";
import { DebtSheet, type DebtSheetMode } from "./DebtSheet";
import { archiveDebtMessage, debtStats, debtView } from "./debts";
import styles from "./DebtsPage.module.css";

/** Search earns its place only on a long list; a `?q=` already in the URL stays visible so it can be cleared. */
const SEARCH_MIN = 8;

export function DebtsPage() {
  const [q, setSearch] = usePageQuery();
  const debts = useDebts();
  const archive = useArchiveDebt();
  const restore = useRestoreDebt();
  const toast = useToast();
  const busy = useRef(false);

  const [detailId, setDetailId] = useState<number | null>(null);
  const [sheet, setSheet] = useState<DebtSheetMode | null>(null);
  const [reconcile, setReconcile] = useState<ReconcileTarget | null>(null);
  const [confirm, setConfirm] = useState<Debt | null>(null);
  const [busyId, setBusyId] = useState<number | null>(null);
  const [confirming, setConfirming] = useState(false);

  const state = debts.data;
  const failed = debts.isError && !isAuthRedirect(debts.error) && !state;

  function onAction(a: DebtAction, debt: Debt) {
    setDetailId(null);
    if (a === "pay" || a === "edit") setSheet({ kind: a, debt });
    else if (a === "reconcile") setReconcile({ kind: "debt", id: debt.id, name: debt.name, currentMinor: debt.balanceMinor });
    else setConfirm(debt);
  }

  async function onRestore(id: number) {
    if (busy.current) return;
    busy.current = true;
    setBusyId(id);
    try {
      await restore.mutateAsync(id);
      toast.success("Restored");
    } catch (err) {
      showMutationError(toast, err, "restore debt");
    } finally {
      busy.current = false;
      setBusyId(null);
    }
  }

  async function onConfirm() {
    if (!confirm || busy.current) return;
    busy.current = true;
    setConfirming(true);
    try {
      await archive.mutateAsync(confirm.id);
      toast.success(`Archived ${confirm.name}`);
    } catch (err) {
      showMutationError(toast, err, "archive debt");
    } finally {
      busy.current = false;
      setConfirming(false);
      setConfirm(null);
    }
  }

  const owned = state ? filterByName(state.owned, q) : [];
  const shared = state ? filterByName(state.shared, q) : [];

  const detail = state ? ([...state.owned, ...state.shared].find((d) => d.id === detailId) ?? null) : null;
  const empty = !!state && state.owned.length === 0 && state.shared.length === 0;
  const count = state ? state.owned.length + state.shared.length : 0;

  const row = (d: Debt) => {
    const v = debtView(d);
    return (
      <ListRow
        key={d.id}
        title={d.name}
        secondary={v.paidText}
        trailing={v.balanceText}
        progress={<ProgressBar pct={v.fillPct} label={`${d.name} progress`} />}
        onClick={() => setDetailId(d.id)}
      />
    );
  };

  return (
    <div className={styles.page}>
      <PageHeader
        title="Debts"
        action={
          state && !empty ? (
            <Button size="sm" icon={<Plus size={16} />} onClick={() => setSheet({ kind: "create" })}>
              Add debt
            </Button>
          ) : undefined
        }
      >
        {state && (count > SEARCH_MIN || q) && <SearchField label="Search debts" value={q} onChange={setSearch} />}
      </PageHeader>
      {failed ? (
        <div className={styles.error} role="alert">
          <p>Couldn't load your debts.</p>
          <Button variant="secondary" size="sm" onClick={() => void debts.refetch()}>
            Retry
          </Button>
        </div>
      ) : !state ? (
        <div aria-busy="true">
          <div className={styles.skeletonStats} aria-hidden="true" />
          <div className={styles.skeletonList} aria-hidden="true" />
        </div>
      ) : (
        <>
          {empty ? (
            <EmptyState title="No debts" action={<Button icon={<Plus size={16} />} onClick={() => setSheet({ kind: "create" })}>Add debt</Button>} />
          ) : (
            <>
              {state.owned.length > 0 && <StatRow label="Debt totals" stats={debtStats(state)} />}
              {owned.length === 0 && shared.length === 0 ? (
                <EmptyState title="No match" />
              ) : (
                <>
                  {owned.length > 0 && <div className={styles.group}>{owned.map(row)}</div>}
                  {shared.length > 0 && (
                    <Section title="Shared">
                      {shared.map(row)}
                    </Section>
                  )}
                </>
              )}
            </>
          )}
          <ArchivedDrawer title="Archived debts" items={state.archived} busyId={busyId} onRestore={(id) => void onRestore(id)} />
        </>
      )}
      <DebtDetailSheet
        debt={detail}
        onAction={onAction}
        onEditPayment={(debt, payment) => {
          setDetailId(null);
          setSheet({ kind: "payment", debt, payment });
        }}
        onClose={() => setDetailId(null)}
      />
      <DebtSheet mode={sheet} onClose={() => setSheet(null)} />
      <ReconcileSheet target={reconcile} onClose={() => setReconcile(null)} />
      <ConfirmDialog
        open={confirm !== null}
        title="Archive debt"
        message={confirm ? archiveDebtMessage(confirm.name) : ""}
        confirmLabel="Archive"
        busy={confirming}
        onConfirm={() => void onConfirm()}
        onCancel={() => setConfirm(null)}
      />
    </div>
  );
}
