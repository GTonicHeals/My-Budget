import { formatMoney, plural } from "../../ui/format";
import { ProgressBar } from "../../ui/ProgressBar";
import type { MonthTiming } from "../home/timing";
import styles from "./CapSummary.module.css";
import { remainingLabel, type PlanSummary } from "./plan";

interface Props {
  summary: PlanSummary;
  timing: MonthTiming;
}

const money = (minor: number) => formatMoney(minor, { cents: "auto" });

export function CapSummary({ summary: s, timing }: Props) {
  const hasBudget = s.budgetMinor > 0;
  const tone = s.status === "good" ? "ink" : s.status;
  return (
    <section className={styles.hero} aria-label="Month summary">
      <p className={styles.label}>Spent</p>
      <p className={styles.figure} data-testid="cap-hero">
        <span className={`${styles.big} num`}>{money(s.spentMinor)}</span>
        {hasBudget && <span className={`${styles.of} num`}> of {money(s.budgetMinor)}</span>}
      </p>
      {hasBudget && <ProgressBar pct={s.pct} tone={tone} label="Spent of budget" />}
      <p className={`${styles.foot} num`}>
        {hasBudget ? (
          <span className={s.remainingMinor < 0 ? styles.over : undefined}>{remainingLabel(s, timing)}</span>
        ) : (
          <span>No budgets yet</span>
        )}
        {s.overCount > 0 && (
          <span className={styles.over}>
            {s.overCount} {plural(s.overCount, "category", "categories")} over
          </span>
        )}
        {s.unbudgetedMinor > 0 && <span>{money(s.unbudgetedMinor)} unbudgeted</span>}
      </p>
    </section>
  );
}
