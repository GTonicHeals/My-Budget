import type { BudgetMonth } from "../../api/types";
import { formatMoney, plural } from "../../ui/format";
import type { monthTiming } from "./timing";
import styles from "./Hero.module.css";

interface HeroProps {
  month: BudgetMonth;
  timing: ReturnType<typeof monthTiming>;
  /** Month name only, e.g. "November". */
  monthName: string;
  readOnly: boolean;
  onSetUpBudgets(): void;
}

export function Hero({ month, timing, monthName, readOnly, onSetUpBudgets }: HeroProps) {
  const budgeted = month.budgetedMinor;
  const spent = month.spentMinor;
  const left = month.leftToSpendMinor;
  const income = month.incomeMinor;
  const upcoming = month.upcomingIncomeMinor || 0;
  const unbudgeted = month.unbudgetedSpentMinor || 0;
  const net = month.netMinor;
  const hasBudget = budgeted > 0;
  const over = hasBudget && left < 0;
  const nCats = month.groups.reduce((n, g) => n + g.categories.filter((c) => c.hasBudget).length, 0);

  let tail = "";
  if (timing.isCurrent && left > 0 && timing.daysLeft >= 1) {
    tail = ` · about ${formatMoney(Math.floor(left / timing.daysLeft))}/day for the ${timing.daysLeft} ${plural(timing.daysLeft, "day", "days")} left`;
  } else if (timing.isCurrent && over && timing.daysLeft >= 1) {
    tail = ` · ${timing.daysLeft} ${plural(timing.daysLeft, "day", "days")} still to go`;
  } else if (timing.isPast) {
    tail = ` · ${monthName} is closed`;
  } else if (timing.isFuture) {
    tail = " · this month hasn't started";
  }

  const pct = hasBudget ? Math.round((spent / budgeted) * 100) : null;
  const netText =
    !income && !spent
      ? "nothing in or out yet"
      : net >= 0
        ? "earned more than spent"
        : upcoming > 0
          ? `${formatMoney(upcoming)} income still to come`
          : "spent more than earned";

  const stats = [
    {
      label: "Income",
      value: formatMoney(income),
      meta: upcoming > 0 ? `+ ${formatMoney(upcoming)} scheduled` : "received this month",
    },
    {
      label: "Budgeted",
      value: formatMoney(budgeted),
      meta: nCats ? `across ${nCats} ${plural(nCats, "category", "categories")}` : "nothing budgeted yet",
    },
    { label: "Spent", value: formatMoney(spent), meta: pct === null ? "no budgets set" : `${pct}% of budget` },
    { label: "Net", value: formatMoney(net, { sign: true }), meta: netText },
  ];

  return (
    <section className={styles.hero} aria-label="Budget summary">
      <p className={styles.eyebrow}>
        {over ? "Over budget" : "Left to spend"} · {monthName}
      </p>
      <p className={`${styles.big} ${over ? styles.over : ""}`}>
        {hasBudget ? formatMoney(Math.abs(left)) : formatMoney(0)}
      </p>
      {hasBudget ? (
        <p className={styles.status}>
          <span className={over ? styles.over : styles.pos}>{over ? "Over budget" : "On track"}</span>
          {` · ${formatMoney(spent)} of ${formatMoney(budgeted)} spent${tail}`}
          {unbudgeted > 0 && (
            <span className={styles.note}>
              Includes {formatMoney(unbudgeted)} spent in categories without a budget.
            </span>
          )}
        </p>
      ) : (
        <p className={styles.status}>
          {`No budgets for ${monthName} yet — set a monthly amount per category to track what's left.`}
          {!readOnly && (
            <button type="button" className={styles.setup} onClick={onSetUpBudgets}>
              Set up budgets
            </button>
          )}
        </p>
      )}
      <dl className={styles.stats}>
        {stats.map((s) => (
          <div key={s.label} className={styles.stat}>
            <dt>{s.label}</dt>
            <dd className={styles.value}>{s.value}</dd>
            <dd className={styles.meta}>{s.meta}</dd>
          </div>
        ))}
      </dl>
    </section>
  );
}
