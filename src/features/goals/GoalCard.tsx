import { Archive, ArrowDown, ArrowUp, Pencil, Scale } from "lucide-react";
import { useId, useState } from "react";
import { useSavingsHistory } from "../../api/balanceQueries";
import type { SavingsAccount, SavingsContribution, SavingsState } from "../../api/types";
import { HistoryList } from "../../ui/HistoryList";
import { contributionRow, goalView } from "./goals";
import styles from "./GoalCard.module.css";

export type GoalAction = "deposit" | "withdraw" | "edit" | "reconcile" | "archive";

interface Props {
  goal: SavingsAccount;
  state: SavingsState;
  onAction(a: GoalAction, goal: SavingsAccount): void;
  onEditEntry(goal: SavingsAccount, entry: SavingsContribution): void;
}

export function GoalCard({ goal, state, onAction, onEditEntry }: Props) {
  const v = goalView(goal, state);
  const [open, setOpen] = useState(false);
  const panelId = useId();
  const history = useSavingsHistory(goal.id, open);
  const entries = history.data ?? [];
  const rows = entries.map((c) => contributionRow(c, v.canWrite));
  const historyState = history.isError ? "error" : history.data ? "ready" : "loading";

  return (
    <article className={styles.card} aria-label={goal.name}>
      <header className={styles.head}>
        <strong className={styles.name}>{goal.name}</strong>
        {v.tags.map((t) => (
          <span key={t} className={`${styles.tag} ${t === "Funded" ? styles.tagGood : ""}`}>
            {t}
          </span>
        ))}
      </header>
      <p className={styles.balance}>
        <span className={styles.amount}>{v.balanceText}</span>
        {v.targetText !== null ? ` of ${v.targetText}` : " saved"}
      </p>
      <p className={styles.meta}>{v.meta}</p>
      {v.hasTarget && (
        <div
          className={styles.bar}
          role="progressbar"
          aria-label={`${goal.name} progress`}
          aria-valuenow={Math.min(v.pct, 100)}
          aria-valuemin={0}
          aria-valuemax={100}
        >
          <div className={styles.fill} style={{ width: `${v.fillPct}%`, background: v.funded ? "var(--pos)" : "var(--ink)" }} />
        </div>
      )}
      <div className={styles.actions}>
        {v.canWrite && (
          <>
            <button type="button" className={`${styles.btn} ${styles.primary} pm-tap`} onClick={() => onAction("deposit", goal)}>
              <ArrowUp size={16} aria-hidden="true" /> Deposit
            </button>
            <button
              type="button"
              className={`${styles.btn} ${styles.ghost} pm-tap`}
              disabled={!v.canWithdraw}
              onClick={() => onAction("withdraw", goal)}
            >
              <ArrowDown size={16} aria-hidden="true" /> Withdraw
            </button>
          </>
        )}
        {v.canManage && (
          <span className={styles.icons}>
            <button type="button" className={`${styles.icon} pm-tap`} aria-label={`Edit ${goal.name} goal`} onClick={() => onAction("edit", goal)}>
              <Pencil size={16} aria-hidden="true" />
            </button>
            <button type="button" className={`${styles.icon} pm-tap`} aria-label={`Reconcile ${goal.name}`} onClick={() => onAction("reconcile", goal)}>
              <Scale size={16} aria-hidden="true" />
            </button>
            <button type="button" className={`${styles.icon} pm-tap`} aria-label={`Archive ${goal.name}`} onClick={() => onAction("archive", goal)}>
              <Archive size={16} aria-hidden="true" />
            </button>
          </span>
        )}
      </div>
      <button type="button" className={`${styles.disclosure} pm-tap`} aria-expanded={open} aria-controls={panelId} onClick={() => setOpen((o) => !o)}>
        Activity
      </button>
      {open && (
        <div id={panelId} className={styles.panel}>
          <HistoryList
            state={historyState}
            rows={rows}
            emptyText="No activity yet."
            onEdit={(id) => {
              const entry = entries.find((c) => c.id === id);
              if (entry) onEditEntry(goal, entry);
            }}
          />
        </div>
      )}
    </article>
  );
}
