import { Archive, CalendarDays, Check, HandCoins, Pencil, Scale, Trophy } from "lucide-react";
import { useId, useState } from "react";
import { useDebtHistory } from "../../api/balanceQueries";
import type { Debt, DebtPayment } from "../../api/types";
import { HistoryList } from "../../ui/HistoryList";
import { debtView, paymentRow, RING_C, ringOffset } from "./debts";
import styles from "./DebtCard.module.css";

export type DebtAction = "pay" | "edit" | "reconcile" | "archive";

interface Props {
  debt: Debt;
  onAction(a: DebtAction, d: Debt): void;
  onEditPayment(d: Debt, p: DebtPayment): void;
}

export function DebtCard({ debt, onAction, onEditPayment }: Props) {
  const v = debtView(debt);
  const paid = debt.isPaidOff;
  const [open, setOpen] = useState(false);
  const panelId = useId();
  const history = useDebtHistory(debt.id, open);
  const payments = history.data ?? [];
  const rows = payments.map(paymentRow);
  const historyState = history.isError ? "error" : history.data ? "ready" : "loading";
  const tone = paid ? "var(--pos)" : "var(--over)";

  return (
    <article className={styles.card} aria-label={debt.name}>
      <div className={styles.top}>
        <div className={styles.ringWrap}>
          <svg className={styles.ring} viewBox="0 0 80 80" aria-hidden="true">
            <circle cx="40" cy="40" r="34" fill="none" stroke="var(--fill)" strokeWidth="8" />
            <circle
              cx="40"
              cy="40"
              r="34"
              fill="none"
              stroke={paid ? "var(--pos)" : "var(--ink)"}
              strokeWidth="8"
              strokeLinecap="round"
              strokeDasharray={RING_C}
              strokeDashoffset={ringOffset(v.fillPct)}
              transform="rotate(-90 40 40)"
            />
          </svg>
          <span className={styles.centre} aria-hidden="true">
            {paid ? <Check size={22} /> : `${v.pct}%`}
          </span>
          <span className={styles.srOnly}>{`${v.pct}% paid off`}</span>
        </div>
        <div className={styles.main}>
          <div className={styles.head}>
            <strong className={styles.name}>{debt.name}</strong>
            {!debt.isOwned && <span className={styles.pill}>Shared</span>}
          </div>
          {v.badge && (
            <span className={styles.badge}>
              <Trophy size={14} aria-hidden="true" /> {v.badge}
            </span>
          )}
          <p className={styles.balance} style={{ color: tone }}>
            {v.balanceText}
          </p>
          <p className={styles.meta}>{v.originalText}</p>
          {v.eta && (
            <p className={styles.meta}>
              <CalendarDays size={14} aria-hidden="true" />{" "}
              {"month" in v.eta ? (
                <>
                  Debt-free <strong>{v.eta.month}</strong>
                </>
              ) : (
                "No automated payments yet"
              )}
            </p>
          )}
        </div>
      </div>
      <div className={styles.actions}>
        <button type="button" className={`${styles.btn} pm-tap`} disabled={paid} onClick={() => onAction("pay", debt)}>
          <HandCoins size={16} aria-hidden="true" /> {paid ? "Paid off" : "Payment"}
        </button>
        {debt.isOwned && (
          <span className={styles.icons}>
            <button type="button" className={`${styles.icon} pm-tap`} aria-label={`Reconcile ${debt.name}`} onClick={() => onAction("reconcile", debt)}>
              <Scale size={16} aria-hidden="true" />
            </button>
            <button type="button" className={`${styles.icon} pm-tap`} aria-label={`Edit ${debt.name}`} onClick={() => onAction("edit", debt)}>
              <Pencil size={16} aria-hidden="true" />
            </button>
            <button type="button" className={`${styles.icon} pm-tap`} aria-label={`Archive ${debt.name}`} onClick={() => onAction("archive", debt)}>
              <Archive size={16} aria-hidden="true" />
            </button>
          </span>
        )}
      </div>
      <button type="button" className={`${styles.disclosure} pm-tap`} aria-expanded={open} aria-controls={panelId} onClick={() => setOpen((o) => !o)}>
        Payment history
      </button>
      {open && (
        <div id={panelId} className={styles.panel}>
          <HistoryList
            state={historyState}
            rows={rows}
            emptyText="No payments yet."
            onEdit={(id) => {
              const p = payments.find((x) => x.id === id);
              if (p) onEditPayment(debt, p);
            }}
          />
        </div>
      )}
    </article>
  );
}
