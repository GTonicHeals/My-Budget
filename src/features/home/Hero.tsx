import { WARN_SHARE } from "../../api/budgetStatus";
import type { BudgetMonth } from "../../api/types";
import { formatMoney, plural } from "../../ui/format";
import { Button } from "../../ui/Button";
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

  let tail = "";
  if (timing.isCurrent && left > 0 && timing.daysLeft >= 1) {
    tail = ` · ${formatMoney(Math.floor(left / timing.daysLeft), { cents: false })}/day for ${timing.daysLeft} ${plural(timing.daysLeft, "day", "days")}`;
  } else if (timing.isPast) {
    tail = " · closed";
  } else if (timing.isFuture) {
    tail = " · not started";
  }

  return (
    <section className={styles.hero} aria-label="Budget summary">
      <p className={styles.label}>Left to spend</p>
      <p className={`${styles.big} num ${over ? styles.over : ""}`}>{money(hasBudget ? left : 0)}</p>
      {hasBudget ? (
        <p className={styles.status}>
          {over && (
            <>
              <span className={styles.over}>Over budget</span>
              {" · "}
            </>
          )}
          {warn && (
            <>
              <span className={styles.warn}>At risk</span>
              {" · "}
            </>
          )}
          {`${money(spent)} of ${money(budgeted)} spent${tail}`}
          {unbudgeted > 0 && <span className={styles.note}>{money(unbudgeted)} unbudgeted</span>}
        </p>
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
