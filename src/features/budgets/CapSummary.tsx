import { formatMoney, plural } from "../../ui/format";
import type { MonthTiming } from "../home/timing";
import styles from "./CapSummary.module.css";
import { remainingLabel, summaryLabel, type PlanSummary } from "./plan";

interface Props {
  summary: PlanSummary;
  timing: MonthTiming;
  month: number;
}

export function CapSummary({ summary: s, timing, month }: Props) {
  const hasBudget = s.budgetMinor > 0;
  const onTrack = hasBudget && s.overCount === 0 && s.unbudgetedCount === 0;
  return (
    <section className={styles.card} aria-label="Month summary">
      <div className={styles.label}>{summaryLabel(timing, month)}</div>
      <div className={styles.top}>
        <span className={styles.big}>{formatMoney(s.spentMinor)}</span>
        <span className={styles.of}>{hasBudget ? `of ${formatMoney(s.budgetMinor)} planned` : "no budget set yet"}</span>
        {hasBudget && <span className={styles.pct}>{s.pctRounded}%</span>}
      </div>
      {hasBudget && (
        <div className={styles.bar} aria-hidden="true">
          <span className={`${styles.fill} ${styles[s.status]}`} style={{ width: `${s.pct}%` }} />
        </div>
      )}
      <div className={styles.foot}>
        <span>{remainingLabel(s, timing)}</span>
        {s.overCount > 0 && (
          <span className={`${styles.chip} ${styles.chipOver}`}>
            {s.overCount} {plural(s.overCount, "category", "categories")} over
          </span>
        )}
        {s.unbudgetedCount > 0 && (
          <span className={styles.chip} title={`${formatMoney(s.unbudgetedMinor)} spent with no budget set`}>
            {s.unbudgetedCount} unbudgeted
          </span>
        )}
        {onTrack && <span className={`${styles.chip} ${styles.chipGood}`}>On track</span>}
      </div>
    </section>
  );
}
