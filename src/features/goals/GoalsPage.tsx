import { ArrowLeftRight, Plus, Search, X } from "lucide-react";
import { useId, useRef, useState } from "react";
import { useSearchParams } from "react-router";
import { isAuthRedirect } from "../../api/client";
import { useArchiveGoal, useDeleteGoal, useRestoreGoal, useSavings } from "../../api/balanceQueries";
import type { ReconcileTarget } from "../../api/balanceQueries";
import type { SavingsAccount } from "../../api/types";
import { ArchivedDrawer } from "../../ui/ArchivedDrawer";
import { ConfirmDialog } from "../../ui/ConfirmDialog";
import field from "../../ui/Field.module.css";
import { formatMoney } from "../../ui/format";
import { KpiTiles } from "../../ui/KpiTiles";
import { showMutationError } from "../../ui/mutationError";
import { useToast } from "../../ui/Toast";
import { ReconcileSheet } from "../accounts/ReconcileSheet";
import { GoalCard, type GoalAction } from "./GoalCard";
import { GoalSheet, type GoalSheetMode } from "./GoalSheet";
import { archiveGoalMessage, canTransfer, deleteGoalMessage, filterByName, goalKpis, transferBlocker } from "./goals";
import { TransferSheet } from "./TransferSheet";
import styles from "./GoalsPage.module.css";

type Confirm = { kind: "archive"; goal: SavingsAccount } | { kind: "delete"; id: number; name: string };

export function GoalsPage() {
  const [params, setParams] = useSearchParams();
  const q = params.get("q") ?? "";
  const savings = useSavings();
  const archive = useArchiveGoal();
  const restore = useRestoreGoal();
  const del = useDeleteGoal();
  const toast = useToast();
  const blockerId = useId();
  const busy = useRef(false);

  const [sheet, setSheet] = useState<GoalSheetMode | null>(null);
  const [transferOpen, setTransferOpen] = useState(false);
  const [reconcile, setReconcile] = useState<ReconcileTarget | null>(null);
  const [confirm, setConfirm] = useState<Confirm | null>(null);
  // Keep the last confirm so the dialog copy doesn't flip while it closes.
  const lastConfirm = useRef<Confirm | null>(null);
  if (confirm) lastConfirm.current = confirm;
  const shown = confirm ?? lastConfirm.current;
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

  const state = savings.data;
  const failed = savings.isError && !isAuthRedirect(savings.error) && !state;

  function onAction(a: GoalAction, goal: SavingsAccount) {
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

  const blocker = state ? transferBlocker(state) : null;
  const goals = state ? filterByName(state.accounts, q) : [];

  return (
    <div className={styles.page}>
      <div className={styles.head}>
        <h1 className={styles.heading}>Goals</h1>
      </div>
      {failed ? (
        <div className={styles.error} role="alert">
          <p>Couldn't load your goals.</p>
          <button type="button" className={`${styles.retry} pm-tap`} onClick={() => void savings.refetch()}>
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
              <Plus size={16} aria-hidden="true" /> New goal
            </button>
            <button
              type="button"
              className={`${styles.btn} ${styles.soft} pm-tap`}
              disabled={!canTransfer(state)}
              aria-describedby={blocker ? blockerId : undefined}
              onClick={() => setTransferOpen(true)}
            >
              <ArrowLeftRight size={16} aria-hidden="true" /> Transfer / allocate
            </button>
            <span className={styles.pool}>
              Checking pool: <strong>{formatMoney(state.checkingMinor, { sign: state.checkingMinor < 0 })}</strong>
            </span>
            <div className={styles.search}>
              <Search size={16} aria-hidden="true" className={styles.searchIcon} />
              <input
                type="search"
                className={`${field.control} ${styles.searchInput}`}
                aria-label="Search goals"
                placeholder="Search goals"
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
          {blocker && (
            <p id={blockerId} className={styles.blocker}>
              {blocker}
            </p>
          )}
          <div className={styles.body}>
            <KpiTiles label="Goal totals" tiles={goalKpis(state)} />
            {state.accounts.length === 0 ? (
              <div className={styles.empty}>
                <p>No savings goals yet — create one to start tracking.</p>
                <button type="button" className={`${styles.btn} ${styles.primary} pm-tap`} onClick={() => setSheet({ kind: "create" })}>
                  <Plus size={16} aria-hidden="true" /> New goal
                </button>
              </div>
            ) : goals.length === 0 ? (
              <div className={styles.empty}>
                <p>No goal matches "{q}".</p>
              </div>
            ) : (
              <div className={styles.grid}>
                {goals.map((g) => (
                  <GoalCard
                    key={g.id}
                    goal={g}
                    state={state}
                    onAction={onAction}
                    onEditEntry={(goal, entry) => setSheet({ kind: "entry", goal, entry })}
                  />
                ))}
              </div>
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
          </div>
          <TransferSheet open={transferOpen} state={state} onClose={() => setTransferOpen(false)} />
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
