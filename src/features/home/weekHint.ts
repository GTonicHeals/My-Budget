import type { BudgetReportRow } from "../../api/types";
import { formatMoney } from "../../ui/format";

export interface WeekHint {
  text: string;
  tone: "good" | "warn" | "over";
}

const money = (minor: number) => formatMoney(minor, { cents: "auto" });

/**
 * Home's per-category weekly line, keyed by category id: this week's spend against the week's allowance
 * (what was left of the cap when the week began, spread evenly to month-end; server-computed). Only for
 * categories with Show weekly on and an allowance (current month, cap set).
 */
export function weekHints(rows: BudgetReportRow[]): Map<number, WeekHint> {
  const out = new Map<number, WeekHint>();
  for (const r of rows) {
    if (!r.showWeekly || r.perWeekMinor == null || r.weekAllowanceMinor == null) continue;
    const left = r.weekAllowanceMinor - r.weekSpentMinor;
    const head = `This week ${money(r.weekSpentMinor)} of ${money(r.weekAllowanceMinor)}`;
    if (left < 0) {
      out.set(r.categoryId, { text: `${head} · ${money(-left)} over`, tone: "over" });
      continue;
    }
    const pace = r.aheadOfPace == null ? "" : r.aheadOfPace ? " · ahead of pace" : " · on pace";
    out.set(r.categoryId, { text: `${head} · ${money(left)} left${pace}`, tone: r.aheadOfPace ? "warn" : "good" });
  }
  return out;
}
