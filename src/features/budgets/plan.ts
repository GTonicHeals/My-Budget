import type { BudgetReportRow } from "../../api/types";
import { monthName } from "../../ui/dates";
import { formatMoney, plural } from "../../ui/format";
import type { MonthTiming } from "../home/timing";

const MINUS = "\u2212";

/** The editable state of one plan row: the typed monthly limit (dollars) and the carry switch. */
export interface CapDraft {
  limit: string;
  carry: boolean;
}

export function draftOf(r: BudgetReportRow): CapDraft {
  return { limit: String((r.templateLimitMinor ?? 0) / 100), carry: r.carryOverEnabled };
}

/** Blank means no cap (0); a finite non-negative number is itself; anything else is invalid (null). */
export function parseLimit(s: string): number | null {
  const t = s.trim();
  if (t === "") return 0;
  const n = Number(t);
  return Number.isFinite(n) && n >= 0 ? n : null;
}

export function limitMinorOf(d: CapDraft): number {
  return Math.round(Math.max(0, parseLimit(d.limit) ?? 0) * 100);
}

/** The cap in force this month: the typed limit plus carry-over when carry is on, never below zero. */
export function effectiveMinor(r: BudgetReportRow, d: CapDraft): number {
  return Math.max(0, limitMinorOf(d) + (d.carry ? r.carryOverMinor : 0));
}

export function isChanged(r: BudgetReportRow, d: CapDraft): boolean {
  return limitMinorOf(d) !== (r.templateLimitMinor ?? 0) || d.carry !== r.carryOverEnabled;
}

export type CapStatus = "good" | "warn" | "over" | "none";

/** Spent share of the cap at which a row turns amber. */
export const WARN_SHARE = 0.8;

export function capStatus(spentMinor: number, effMinor: number): CapStatus {
  if (effMinor <= 0) return "none";
  if (spentMinor > effMinor) return "over";
  return spentMinor / effMinor >= WARN_SHARE ? "warn" : "good";
}

const WARN_PCT = `${Math.round(WARN_SHARE * 100)}%`;

export const STATUS_LABEL: Record<CapStatus, { short: string; long: string }> = {
  good: { short: "On track", long: `On track: under ${WARN_PCT} of the budget spent` },
  warn: { short: `${WARN_PCT}+ spent`, long: `Getting close: ${WARN_PCT} or more of the budget spent` },
  over: { short: "Over", long: "Over budget" },
  none: { short: "No budget", long: "No budget set for this month" },
};

/** Footer remaining: same sign glyph and tone rules as a row's remainingCell. */
export function totalRemainingCell(budgetMinor: number, remainingMinor: number): { tone: "good" | "zero" | "over" | "none"; text: string } {
  const text = remainingMinor < 0 ? MINUS + formatMoney(-remainingMinor) : formatMoney(remainingMinor);
  if (budgetMinor <= 0) return { tone: "none", text };
  return { tone: remainingMinor < 0 ? "over" : remainingMinor === 0 ? "zero" : "good", text };
}

export function remainingCell(
  r: BudgetReportRow,
  d: CapDraft,
): { tone: "good" | "zero" | "over" | "unbudgeted" | "none"; text: string } {
  const eff = effectiveMinor(r, d);
  if (eff > 0 || limitMinorOf(d) > 0) {
    const rem = eff - r.spentMinor;
    return {
      tone: rem < 0 ? "over" : rem === 0 ? "zero" : "good",
      text: rem < 0 ? MINUS + formatMoney(-rem) : formatMoney(rem),
    };
  }
  if (r.spentMinor > 0) return { tone: "unbudgeted", text: "No budget" };
  return { tone: "none", text: "\u2014" };
}

export function progressPct(r: BudgetReportRow, d: CapDraft): number {
  const eff = effectiveMinor(r, d);
  return eff > 0 ? Math.min(100, (r.spentMinor / eff) * 100) : 0;
}

export function rowTags(r: BudgetReportRow): string[] {
  const tags: string[] = [];
  if (r.isFromDefault && (r.templateLimitMinor ?? 0) > 0) tags.push("from default");
  if (r.carryOverEnabled && r.carryOverMinor !== 0) {
    tags.push(`${r.carryOverMinor > 0 ? "+" : MINUS}${formatMoney(Math.abs(r.carryOverMinor))} rolled over`);
  }
  return tags;
}

export function isPinned(r: BudgetReportRow, d: CapDraft): boolean {
  return r.defaultBudgetMinor > 0 && r.defaultBudgetMinor === limitMinorOf(d);
}

export function pinLabel(r: BudgetReportRow, d: CapDraft): string {
  if (isPinned(r, d)) {
    return `${formatMoney(r.defaultBudgetMinor)} is this category's default for future months. Click to clear it.`;
  }
  const amt = limitMinorOf(d);
  if (amt > 0) return `Pin ${formatMoney(amt)} as the monthly default for future months.`;
  return "Enter a budget, then pin it as the default for future months.";
}

export const CARRY_LABEL = "Carry: roll this month's unspent money (or overspending) into next month's budget";

export interface WeeklyLine {
  leftText: string;
  tone: "good" | "zero" | "over";
  ofText: string;
  basis: string;
  planTitle: string;
  pace: "on" | "ahead" | null;
}

export function weeklyLine(r: BudgetReportRow): WeeklyLine | null {
  if (!r.showWeekly || r.perWeekMinor == null || r.weekAllowanceMinor == null) return null;
  const left = r.weekAllowanceMinor - r.weekSpentMinor;
  const limit = formatMoney(r.limitMinor ?? 0);
  const perWeek = formatMoney(r.perWeekMinor);
  return {
    leftText: left < 0 ? `${formatMoney(-left)} over` : left === 0 ? `${formatMoney(0)} left` : `${formatMoney(left)} left`,
    tone: left < 0 ? "over" : left === 0 ? "zero" : "good",
    ofText: `of ${formatMoney(r.weekAllowanceMinor)}`,
    basis:
      r.weekStartLeftMinor != null && r.weekStartDaysLeft
        ? `from ${formatMoney(r.weekStartLeftMinor)} left over ${r.weekStartDaysLeft} ${plural(r.weekStartDaysLeft, "day", "days")}`
        : `${limit}/mo \u2248 ${perWeek}/wk`,
    planTitle: `Plan: ${limit}/mo \u2248 ${perWeek}/wk. Each week gets an even share of what\u2019s left of the month.`,
    pace: r.aheadOfPace == null ? null : r.aheadOfPace ? "ahead" : "on",
  };
}

export interface PlanSummary {
  spentMinor: number;
  budgetMinor: number;
  remainingMinor: number;
  /** Spent share of the budget, capped at 100. */
  pct: number;
  pctRounded: number;
  status: "good" | "warn" | "over";
  overCount: number;
  unbudgetedCount: number;
  unbudgetedMinor: number;
}

export function planSummary(rows: BudgetReportRow[], drafts: Record<number, CapDraft>): PlanSummary {
  let spent = 0;
  let budget = 0;
  let overCount = 0;
  let unbudgetedCount = 0;
  let unbudgetedMinor = 0;
  for (const r of rows) {
    const d = drafts[r.categoryId] ?? draftOf(r);
    const eff = effectiveMinor(r, d);
    spent += r.spentMinor;
    budget += eff;
    if (capStatus(r.spentMinor, eff) === "over") overCount++;
    if (limitMinorOf(d) === 0 && r.spentMinor > 0) {
      unbudgetedCount++;
      unbudgetedMinor += r.spentMinor;
    }
  }
  const pct = budget > 0 ? Math.min(100, (spent / budget) * 100) : 0;
  return {
    spentMinor: spent,
    budgetMinor: budget,
    remainingMinor: budget - spent,
    pct,
    pctRounded: Math.round(pct),
    status: spent > budget ? "over" : pct >= WARN_SHARE * 100 ? "warn" : "good",
    overCount,
    unbudgetedCount,
    unbudgetedMinor,
  };
}

export function summaryLabel(t: MonthTiming, month: number): string {
  if (t.isCurrent) return "Spent so far this month";
  if (t.isPast) return `Spent in ${monthName(month)}`;
  return "Spent so far";
}

export function remainingLabel(s: PlanSummary, t: MonthTiming): string {
  const rem = s.remainingMinor;
  if (rem < 0) return `${formatMoney(-rem)} over`;
  const base = `${formatMoney(rem)} left`;
  if (t.isCurrent && rem > 0 && t.daysLeft > 0) {
    return `${base} \u00b7 about ${formatMoney(Math.floor(rem / t.daysLeft))}/day`;
  }
  return base;
}

export function prevMonthName(month: number): string {
  return monthName(((month + 10) % 12) + 1);
}
