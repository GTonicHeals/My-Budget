import type { BudgetMonth, BudgetMonthRow } from "../../api/types";
import { formatMoneyShort as money, plural } from "../../ui/format";
import type { MonthTiming } from "./timing";

/** A body is plain text with bold spans, as data rather than HTML. */
export type InsightPart = string | { bold: string };

export interface Insight {
  kind: "over" | "unbudgeted" | "pace" | "start" | "ok";
  title: string;
  body: InsightPart[];
  /** Offers a one-tap budget edit; amountDollars is a whole-dollar base budget. */
  raise?: { categoryId: number; amountDollars: number; label: string };
  viewCategoryId?: number;
}

const MINUS = "−";

/**
 * The one thing most worth doing next, in priority order: worst overspend, unbudgeted spending,
 * a category burning faster than the month, else start/reassure. Ported from the legacy dashboard.
 */
export function pickInsight(month: BudgetMonth, timing: MonthTiming): Insight {
  const rows: BudgetMonthRow[] = month.groups.flatMap((g) => g.categories);

  let worst: BudgetMonthRow | null = null;
  for (const r of rows) if (r.status === "Over" && (!worst || r.leftMinor < worst.leftMinor)) worst = r;
  if (worst) {
    // Base budget whose effective amount (base + carry-over) covers the spend, rounded up to whole
    // dollars. Legacy: ceil((spent - carry) / 100) * 100 in cents; here the same value in dollars.
    const raiseDollars = Math.ceil((worst.spentMinor - (worst.carryOverMinor || 0)) / 100);
    const carry = worst.carryOverMinor
      ? ` (${worst.carryOverMinor > 0 ? "+" : MINUS}${money(Math.abs(worst.carryOverMinor))} rolled over)`
      : "";
    const others = rows.filter((r) => r.status === "Over" && r !== worst).length;
    return {
      kind: "over",
      title: "Over budget",
      body: [
        { bold: worst.name },
        " is ",
        { bold: money(-worst.leftMinor) },
        ` over its ${money(worst.budgetMinor)} budget`,
        others
          ? `, and ${others} ${plural(others, "other category is", "other categories are")} over too.`
          : ".",
      ],
      raise: {
        categoryId: worst.categoryId,
        amountDollars: raiseDollars,
        label: `Raise budget to ${money(raiseDollars * 100)}${carry}`,
      },
      viewCategoryId: worst.categoryId,
    };
  }

  const unb = rows.filter((r) => r.status === "Unbudgeted").sort((a, b) => b.spentMinor - a.spentMinor);
  const pace = !timing.isCurrent
    ? undefined
    : rows
        .filter(
          (r) =>
            r.status !== "Over" &&
            r.budgetMinor > 0 &&
            r.spentMinor / r.budgetMinor >= 0.5 &&
            r.spentMinor / r.budgetMinor - timing.frac >= 0.15,
        )
        .sort((a, b) => b.spentMinor / b.budgetMinor - a.spentMinor / a.budgetMinor)[0];

  if (unb.length) {
    const top = unb[0];
    const rounded = Math.ceil(top.spentMinor / 100);
    return {
      kind: "unbudgeted",
      title: "Spending without a budget",
      body: [
        { bold: money(top.spentMinor) },
        " went to ",
        { bold: top.name },
        unb.length > 1
          ? ` (and ${unb.length - 1} ${plural(unb.length - 1, "other category", "other categories")})`
          : "",
        " with no budget set. Give it one so it counts toward your plan.",
      ],
      raise: {
        categoryId: top.categoryId,
        amountDollars: rounded,
        label: `Budget ${money(rounded * 100)} for ${top.name}`,
      },
      viewCategoryId: top.categoryId,
    };
  }
  if (pace) {
    const pct = Math.round((pace.spentMinor / pace.budgetMinor) * 100);
    return {
      kind: "pace",
      title: "Spending ahead of pace",
      body: [
        { bold: pace.name },
        ` is ${pct}% used with ${timing.daysLeft} ${plural(timing.daysLeft, "day", "days")} left — about `,
        { bold: `${money(Math.floor(pace.leftMinor / timing.daysLeft))}/day` },
        " keeps it on budget.",
      ],
      viewCategoryId: pace.categoryId,
    };
  }
  if (!month.budgetedMinor) {
    return {
      kind: "start",
      title: "Start your budget",
      body: ["Set a monthly amount for the categories you spend in, and this card will flag anything going over."],
    };
  }
  return {
    kind: "ok",
    title: "All on plan",
    body: [`Every category is within its budget${timing.isCurrent ? " and on pace" : ""} this month. Nicely done.`],
  };
}
