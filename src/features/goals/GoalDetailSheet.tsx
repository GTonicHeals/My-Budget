import { ArrowDown, ArrowUp } from "lucide-react";
import { useSavingsHistory } from "../../api/balanceQueries";
import type { SavingsAccount, SavingsContribution, SavingsState } from "../../api/types";
import { Button } from "../../ui/Button";
import { HistoryList } from "../../ui/HistoryList";
import { ProgressBar } from "../../ui/ProgressBar";
import { Section } from "../../ui/Section";
import { Sheet } from "../../ui/Sheet";
import { contributionRow, goalView } from "./goals";
import styles from "../../ui/DetailSheet.module.css";

export type GoalAction = "deposit" | "withdraw" | "edit" | "reconcile" | "archive";

interface Props {
  goal: SavingsAccount | null;
  state: SavingsState;
  onAction(a: GoalAction, goal: SavingsAccount): void;
  onEditEntry(goal: SavingsAccount, entry: SavingsContribution): void;
  onClose(): void;
}

export function GoalDetailSheet({ goal, state, onAction, onEditEntry, onClose }: Props) {
  return (
    <Sheet open={goal !== null} onClose={onClose} title={goal?.name ?? "Goal"}>
      {/* Mounted only while open, so history loads on open and not before. */}
      {goal && <GoalDetail goal={goal} state={state} onAction={onAction} onEditEntry={onEditEntry} />}
    </Sheet>
  );
}

function GoalDetail({ goal, state, onAction, onEditEntry }: Omit<Props, "goal" | "onClose"> & { goal: SavingsAccount }) {
  const v = goalView(goal, state);
  const history = useSavingsHistory(goal.id, true);
  const entries = history.data ?? [];
  const rows = entries.map((c) => contributionRow(c, v.canWrite));
  const historyState = history.isError ? "error" : history.data ? "ready" : "loading";
  const sub = [v.targetText !== null ? `of ${v.targetText}` : null, ...v.tags].filter(Boolean).join(" · ");

  return (
    <div className={styles.body}>
      <div className={styles.top}>
        <span className={`${styles.amount} num`}>{v.balanceText}</span>
        {sub && <span className={styles.sub}>{sub}</span>}
      </div>
      {v.hasTarget && <ProgressBar pct={v.fillPct} label={`${goal.name} progress`} />}
      {v.canWrite && (
        <div className={styles.actions}>
          <Button icon={<ArrowUp size={16} />} onClick={() => onAction("deposit", goal)}>
            Deposit
          </Button>
          <Button variant="secondary" icon={<ArrowDown size={16} />} disabled={!v.canWithdraw} onClick={() => onAction("withdraw", goal)}>
            Withdraw
          </Button>
        </div>
      )}
      {v.canManage && (
        <div className={styles.manage}>
          <Button variant="ghost" size="sm" onClick={() => onAction("edit", goal)}>
            Edit
          </Button>
          <Button variant="ghost" size="sm" onClick={() => onAction("reconcile", goal)}>
            Reconcile
          </Button>
          <Button variant="ghost" size="sm" onClick={() => onAction("archive", goal)}>
            Archive
          </Button>
        </div>
      )}
      <Section title="Activity">
        <HistoryList
          state={historyState}
          rows={rows}
          emptyText="No activity yet"
          onEdit={(id) => {
            const entry = entries.find((c) => c.id === id);
            if (entry) onEditEntry(goal, entry);
          }}
        />
      </Section>
    </div>
  );
}
