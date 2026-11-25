import { WARN_SHARE } from "../../api/budgetStatus";
import type { BudgetMonth } from "../../api/types";
import { formatMoney, plural } from "../../ui/format";
import { Button } from "../../ui/Button";
import { ProgressBar } from "../../ui/ProgressBar";
import { StatRow } from "../../ui/Stat";
import type { monthTiming } from "./timing";
import styles from "./Hero.module.css";

interface HeroProps {
  month: BudgetMonth;
  timing: ReturnType<typeof monthTiming>;
  readOnly: boolean;
  onSetUpBudgets(): void;
}

const money = (minor: number, sign = false) => formatMoney(minor, { cents: "auto", sign });

export function Hero({ month, timing, readOnly, onSetUpBudgets }: HeroProps) {
  const budgeted = month.budgetedMinor;
  const spent = month.spentMinor;
  const left = month.leftToSpendMinor;
  const net = month.netMinor;
  const unbudgeted = month.unbudgetedSpentMinor || 0;
  const hasBudget = budgeted > 0;
  const over = hasBudget && left < 0;
  const warn = hasBudget && !over && spent / budgeted >= WARN_SHARE;

  // Caption under the bar: daily allowance on the left, days left on the right (current month only).
  let start = "";
  let end = "";
  if (timing.isCurrent && timing.daysLeft >= 1) {
    if (left > 0) start = `${formatMoney(Math.floor(left / timing.daysLeft), { cents: false })} a day`;
    end = `${timing.daysLeft} ${plural(timing.daysLeft, "day", "days")} left`;
  } else if (timing.isPast) {
    start = "Month closed";
  } else if (timing.isFuture) {
    start = "Not started";
  }

  return (
    <section className={styles.hero} aria-label="Budget summary">
      <p className={styles.label}>
        Left to spend
        {over && <span className={`${styles.pill} ${styles.over}`}>Over budget</span>}
        {warn && <span className={`${styles.pill} ${styles.warn}`}>At risk</span>}
      </p>
      <p className={`${styles.big} num ${over ? styles.over : ""}`}>{money(hasBudget ? left : 0)}</p>
      {hasBudget ? (
        <div className={styles.meter}>
          <ProgressBar
            size="lg"
            pct={(spent / budgeted) * 100}
            tone={over ? "over" : warn ? "warn" : "ink"}
            marker={timing.isCurrent ? timing.frac * 100 : undefined}
            label="Budget spent"
          />
          {(start || end) && (
            <p className={`${styles.caption} num`}>
              <span>{start}</span>
              <span>{end}</span>
            </p>
          )}
          {unbudgeted > 0 && <p className={`${styles.note} num`}>{money(unbudgeted)} unbudgeted</p>}
        </div>
      ) : (
        <p className={styles.status}>
          No budgets yet
          {!readOnly && (
            <Button size="sm" className={styles.setup} onClick={onSetUpBudgets}>
              Set up budgets
            </Button>
          )}
        </p>
      )}
      <StatRow
        label="Month totals"
        stats={[
          { label: "Income", value: money(month.incomeMinor) },
          { label: "Budgeted", value: money(budgeted) },
          { label: "Spent", value: money(spent) },
          { label: "Net", value: money(net, true), tone: net > 0 ? "pos" : net < 0 ? "over" : undefined },
        ]}
      />
    </section>
  );
}
