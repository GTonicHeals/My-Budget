import { HandCoins } from "lucide-react";
import { useDebtHistory } from "../../api/balanceQueries";
import type { Debt, DebtPayment } from "../../api/types";
import { Button } from "../../ui/Button";
import { HistoryList } from "../../ui/HistoryList";
import { ProgressBar } from "../../ui/ProgressBar";
import { Section } from "../../ui/Section";
import { Sheet } from "../../ui/Sheet";
import styles from "../goals/GoalDetailSheet.module.css";
import { debtView, paymentRow } from "./debts";

export type DebtAction = "pay" | "edit" | "reconcile" | "archive";

interface Props {
  debt: Debt | null;
  onAction(a: DebtAction, d: Debt): void;
  onEditPayment(d: Debt, p: DebtPayment): void;
  onClose(): void;
}

export function DebtDetailSheet({ debt, onAction, onEditPayment, onClose }: Props) {
  return (
    <Sheet open={debt !== null} onClose={onClose} title={debt?.name ?? "Debt"}>
      {/* Mounted only while open, so history loads on open and not before. */}
      {debt && <DebtDetail debt={debt} onAction={onAction} onEditPayment={onEditPayment} />}
    </Sheet>
  );
}

function DebtDetail({ debt, onAction, onEditPayment }: Omit<Props, "debt" | "onClose"> & { debt: Debt }) {
  const v = debtView(debt);
  const history = useDebtHistory(debt.id, true);
  const payments = history.data ?? [];
  const rows = payments.map(paymentRow);
  const historyState = history.isError ? "error" : history.data ? "ready" : "loading";
  const sub = [v.paidText, debt.isPaidOff ? "Paid off" : v.eta ? `Debt-free ${v.eta}` : null, debt.isOwned ? null : "Shared"]
    .filter(Boolean)
    .join(" · ");

  return (
    <div className={styles.body}>
      <div className={styles.top}>
        <span className={`${styles.amount} num`}>{v.balanceText}</span>
        <span className={styles.sub}>{sub}</span>
      </div>
      <ProgressBar pct={v.fillPct} label={`${debt.name} progress`} />
      <div className={styles.actions}>
        <Button icon={<HandCoins size={16} />} disabled={debt.isPaidOff} onClick={() => onAction("pay", debt)}>
          Payment
        </Button>
      </div>
      {debt.isOwned && (
        <div className={styles.manage}>
          <Button variant="ghost" size="sm" onClick={() => onAction("edit", debt)}>
            Edit
          </Button>
          <Button variant="ghost" size="sm" onClick={() => onAction("reconcile", debt)}>
            Reconcile
          </Button>
          <Button variant="ghost" size="sm" onClick={() => onAction("archive", debt)}>
            Archive
          </Button>
        </div>
      )}
      <Section title="Payments">
        <HistoryList
          state={historyState}
          rows={rows}
          emptyText="No payments yet"
          onEdit={(id) => {
            const p = payments.find((x) => x.id === id);
            if (p) onEditPayment(debt, p);
          }}
        />
      </Section>
    </div>
  );
}
