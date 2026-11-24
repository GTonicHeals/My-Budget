import { ArrowLeftRight, Plus } from "lucide-react";
import { useId, useRef, useState } from "react";
import { isAuthRedirect } from "../../api/client";
import { useArchiveGoal, useDeleteGoal, useRestoreGoal, useSavings } from "../../api/balanceQueries";
import type { ReconcileTarget } from "../../api/balanceQueries";
import type { SavingsAccount } from "../../api/types";
import { ArchivedDrawer } from "../../ui/ArchivedDrawer";
import { ConfirmDialog } from "../../ui/ConfirmDialog";
import { Button } from "../../ui/Button";
import { EmptyState } from "../../ui/EmptyState";
import { ListRow } from "../../ui/ListRow";
import { PageHeader } from "../../ui/PageHeader";
import { ProgressBar } from "../../ui/ProgressBar";
import { SearchField, usePageQuery } from "../../ui/SearchField";
import { StatRow } from "../../ui/Stat";
import { showMutationError } from "../../ui/mutationError";
import { useToast } from "../../ui/Toast";
import { ReconcileSheet } from "../accounts/ReconcileSheet";
import { GoalDetailSheet, type GoalAction } from "./GoalDetailSheet";
import { GoalSheet, type GoalSheetMode } from "./GoalSheet";
import { archiveGoalMessage, canTransfer, deleteGoalMessage, filterByName, goalStats, goalView } from "./goals";
import { TransferSheet } from "./TransferSheet";
import styles from "./GoalsPage.module.css";

const NO_TRANSFER = "Nothing to transfer";

/** Search earns its place only on a long list; a `?q=` already in the URL stays visible so it can be cleared. */
const SEARCH_MIN = 8;

type Confirm = { kind: "archive"; goal: SavingsAccount } | { kind: "delete"; id: number; name: string };

export function GoalsPage() {
  const [q, setSearch] = usePageQuery();
  const savings = useSavings();
  const archive = useArchiveGoal();
  const restore = useRestoreGoal();
  const del = useDeleteGoal();
  const toast = useToast();
  const busy = useRef(false);

  const [detailId, setDetailId] = useState<number | null>(null);
  const [sheet, setSheet] = useState<GoalSheetMode | null>(null);
  const [transferOpen, setTransferOpen] = useState(false);
  const noTransferId = useId();
  const [reconcile, setReconcile] = useState<ReconcileTarget | null>(null);
  const [confirm, setConfirm] = useState<Confirm | null>(null);
  // Keep the last confirm so the dialog copy doesn't flip while it closes.
  const lastConfirm = useRef<Confirm | null>(null);
  if (confirm) lastConfirm.current = confirm;
  const shown = confirm ?? lastConfirm.current;
  const [busyId, setBusyId] = useState<number | null>(null);
  const [confirming, setConfirming] = useState(false);

  const state = savings.data;
  const failed = savings.isError && !isAuthRedirect(savings.error) && !state;

  function onAction(a: GoalAction, goal: SavingsAccount) {
    setDetailId(null);
    if (a === "deposit" || a === "withdraw" || a === "edit") setSheet({ kind: a, goal });
    else if (a === "reconcile") setReconcile({ kind: "savings", id: goal.id, name: goal.name, currentMinor: goal.balanceMinor });
    else setConfirm({ kind: "archive", goal });
  }

  async function onRestore(id: number) {
    if (busy.current) return;
    busy.current = true;
    setBusyId(id);
    try {
      await restore.mutateAsync(id);
      toast.success("Restored");
    } catch (err) {
      showMutationError(toast, err, "restore goal");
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
      if (confirm.kind === "archive") {
        await archive.mutateAsync(confirm.goal.id);
        toast.success(`Archived ${confirm.goal.name}`);
      } else {
        await del.mutateAsync(confirm.id);
        toast.success("Deleted");
      }
    } catch (err) {
      showMutationError(toast, err, confirm.kind === "archive" ? "archive goal" : "delete goal");
    } finally {
      busy.current = false;
      setConfirming(false);
      setConfirm(null);
    }
  }

  const goals = state ? filterByName(state.accounts, q) : [];
  const detail = state?.accounts.find((g) => g.id === detailId) ?? null;
  const empty = !!state && state.accounts.length === 0;
  const newGoal = (
    <Button size="sm" icon={<Plus size={16} />} onClick={() => setSheet({ kind: "create" })}>
      New goal
    </Button>
  );

  return (
    <div className={styles.page}>
      <PageHeader
        title="Goals"
        action={
          state && !empty ? (
            <div className={styles.headActions}>
              <Button
                variant="secondary"
                size="sm"
                icon={<ArrowLeftRight size={16} />}
                disabled={!canTransfer(state)}
                title={canTransfer(state) ? undefined : NO_TRANSFER}
                aria-describedby={canTransfer(state) ? undefined : noTransferId}
                onClick={() => setTransferOpen(true)}
              >
                Transfer
              </Button>
              {!canTransfer(state) && (
                <span id={noTransferId} className={styles.srOnly}>
                  {NO_TRANSFER}
                </span>
              )}
              {newGoal}
            </div>
          ) : undefined
        }
      >
        {state && (state.accounts.length > SEARCH_MIN || q) && <SearchField label="Search goals" value={q} onChange={setSearch} />}
      </PageHeader>
      {failed ? (
        <div className={styles.error} role="alert">
          <p>Couldn't load your goals.</p>
          <Button variant="secondary" size="sm" onClick={() => void savings.refetch()}>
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
            <EmptyState title="No goals yet" action={<Button icon={<Plus size={16} />} onClick={() => setSheet({ kind: "create" })}>New goal</Button>} />
          ) : (
            <>
              <StatRow label="Goal totals" stats={goalStats(state)} />
              {goals.length === 0 ? (
                <EmptyState title="No match" />
              ) : (
                <div className={styles.group}>
                  {goals.map((g) => {
                    const v = goalView(g, state);
                    const secondary = [v.targetText !== null ? `of ${v.targetText}` : null, ...v.tags].filter(Boolean).join(" · ");
                    return (
                      <ListRow
                        key={g.id}
                        title={g.name}
                        secondary={secondary || undefined}
                        trailing={v.balanceText}
                        progress={v.hasTarget ? <ProgressBar pct={v.fillPct} label={`${g.name} progress`} /> : undefined}
                        onClick={() => setDetailId(g.id)}
                      />
                    );
                  })}
                </div>
              )}
            </>
          )}
          <ArchivedDrawer
            title="Archived goals"
            items={state.archived}
            busyId={busyId}
            onRestore={(id) => void onRestore(id)}
            onDelete={(id) => {
              const g = state.archived.find((a) => a.id === id);
              if (g) setConfirm({ kind: "delete", id, name: g.name });
            }}
          />
          <TransferSheet open={transferOpen} state={state} onClose={() => setTransferOpen(false)} />
          {state && (
            <GoalDetailSheet
              goal={detail}
              state={state}
              onAction={onAction}
              onEditEntry={(goal, entry) => {
                setDetailId(null);
                setSheet({ kind: "entry", goal, entry });
              }}
              onClose={() => setDetailId(null)}
            />
          )}
        </>
      )}
      <GoalSheet mode={sheet} onClose={() => setSheet(null)} />
      <ReconcileSheet target={reconcile} onClose={() => setReconcile(null)} />
      <ConfirmDialog
        open={confirm !== null}
        title={shown?.kind === "delete" ? "Delete goal" : "Archive goal"}
        message={shown ? (shown.kind === "archive" ? archiveGoalMessage(shown.goal) : deleteGoalMessage(shown.name)) : ""}
        confirmLabel={shown?.kind === "delete" ? "Delete" : "Archive"}
        danger={shown?.kind === "delete"}
        busy={confirming}
        onConfirm={() => void onConfirm()}
        onCancel={() => setConfirm(null)}
      />
    </div>
  );
}
