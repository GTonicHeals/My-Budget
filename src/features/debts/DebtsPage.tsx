import { Plus, Search, Users, X } from "lucide-react";
import { useId, useRef, useState } from "react";
import { useSearchParams } from "react-router";
import { isAuthRedirect } from "../../api/client";
import { useArchiveDebt, useDebts, useRestoreDebt } from "../../api/balanceQueries";
import type { ReconcileTarget } from "../../api/balanceQueries";
import type { Debt } from "../../api/types";
import { ArchivedDrawer } from "../../ui/ArchivedDrawer";
import { ConfirmDialog } from "../../ui/ConfirmDialog";
import field from "../../ui/Field.module.css";
import { KpiTiles } from "../../ui/KpiTiles";
import { showMutationError } from "../../ui/mutationError";
import { useToast } from "../../ui/Toast";
import { ReconcileSheet } from "../accounts/ReconcileSheet";
import { filterByName } from "../goals/goals";
import { DebtCard, type DebtAction } from "./DebtCard";
import { DebtSheet, type DebtSheetMode } from "./DebtSheet";
import { archiveDebtMessage, debtKpis } from "./debts";
import styles from "./DebtsPage.module.css";

export function DebtsPage() {
  const [params, setParams] = useSearchParams();
  const q = params.get("q") ?? "";
  const debts = useDebts();
  const archive = useArchiveDebt();
  const restore = useRestoreDebt();
  const toast = useToast();
  const sharedHeadingId = useId();
  const busy = useRef(false);

  const [sheet, setSheet] = useState<DebtSheetMode | null>(null);
  const [reconcile, setReconcile] = useState<ReconcileTarget | null>(null);
  const [confirm, setConfirm] = useState<Debt | null>(null);
  const [busyId, setBusyId] = useState<number | null>(null);
  const [confirming, setConfirming] = useState(false);

  function setSearch(value: string) {
    setParams(
      (p) => {
        const next = new URLSearchParams(p);
        if (value) next.set("q", value);
        else next.delete("q");
        return next;
      },
      { replace: true },
    );
  }

  const state = debts.data;
  const failed = debts.isError && !isAuthRedirect(debts.error) && !state;

  function onAction(a: DebtAction, debt: Debt) {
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

  const card = (d: Debt) => (
    <DebtCard key={d.id} debt={d} onAction={onAction} onEditPayment={(debt, payment) => setSheet({ kind: "payment", debt, payment })} />
  );

  return (
    <div className={styles.page}>
      <div className={styles.head}>
        <h1 className={styles.heading}>Debts</h1>
      </div>
      {failed ? (
        <div className={styles.error} role="alert">
          <p>Couldn't load your debts.</p>
          <button type="button" className={`${styles.retry} pm-tap`} onClick={() => void debts.refetch()}>
            Retry
          </button>
        </div>
      ) : !state ? (
        <div className={styles.body} aria-busy="true">
          <div className={styles.skeleton} style={{ height: 96 }} aria-hidden="true" />
          <div className={styles.skeleton} style={{ height: 180 }} aria-hidden="true" />
          <div className={styles.skeleton} style={{ height: 180 }} aria-hidden="true" />
        </div>
      ) : (
        <>
          <div className={styles.toolbar}>
            <button type="button" className={`${styles.btn} ${styles.primary} pm-tap`} onClick={() => setSheet({ kind: "create" })}>
              <Plus size={16} aria-hidden="true" /> Add debt
            </button>
            <div className={styles.search}>
              <Search size={16} aria-hidden="true" className={styles.searchIcon} />
              <input
                type="search"
                className={`${field.control} ${styles.searchInput}`}
                aria-label="Search debts"
                placeholder="Search debts"
                value={q}
                onChange={(e) => setSearch(e.target.value)}
              />
              {q && (
                <button type="button" className={styles.searchClear} aria-label="Clear search" onClick={() => setSearch("")}>
                  <X size={16} aria-hidden="true" />
                </button>
              )}
            </div>
          </div>
          <div className={styles.body}>
            <KpiTiles label="Debt totals" tiles={debtKpis(state)} />
            {state.owned.length === 0 ? (
              <div className={styles.empty}>
                <p>No debts tracked yet — add one to watch it shrink.</p>
              </div>
            ) : owned.length === 0 && shared.length === 0 ? (
              <div className={styles.empty}>
                <p>No debt matches "{q}".</p>
              </div>
            ) : (
              owned.length > 0 && <div className={styles.grid}>{owned.map(card)}</div>
            )}
            {shared.length > 0 && (
              <section className={styles.shared} aria-labelledby={sharedHeadingId}>
                <h2 id={sharedHeadingId} className={styles.sharedHead}>
                  <Users size={16} aria-hidden="true" /> Shared with me
                </h2>
                <div className={styles.grid}>{shared.map(card)}</div>
              </section>
            )}
            <ArchivedDrawer title="Archived debts" items={state.archived} busyId={busyId} onRestore={(id) => void onRestore(id)} />
          </div>
        </>
      )}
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
