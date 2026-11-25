import { WARN_SHARE } from "../../api/budgetStatus";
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


export function capStatus(spentMinor: number, effMinor: number): CapStatus {
  if (effMinor <= 0) return "none";
  if (spentMinor > effMinor) return "over";
  return spentMinor / effMinor >= WARN_SHARE ? "warn" : "good";
}

const money = (minor: number) => formatMoney(minor, { cents: "auto" });

export interface RowView {
  hasBudget: boolean;
  /** "$188 left", "$100 over", or a dash without a budget. */
  remaining: string;
  /** Colour only when close to (warn) or past (over) the cap. */
  tone: "ink" | "warn" | "over";
  /** "$412 of $600"; without a budget "$45 spent" or "No budget". */
  spentOf: string;
  /** Spent share of the cap, capped at 100. */
  pct: number;
}

export function rowView(r: BudgetReportRow, d: CapDraft): RowView {
  const eff = effectiveMinor(r, d);
  if (eff > 0 || limitMinorOf(d) > 0) {
    const rem = eff - r.spentMinor;
    const st = capStatus(r.spentMinor, eff);
    return {
      hasBudget: true,
      remaining: rem < 0 ? `${money(-rem)} over` : `${money(rem)} left`,
      tone: rem < 0 ? "over" : st === "warn" ? "warn" : "ink",
      spentOf: `${money(r.spentMinor)} of ${money(eff)}`,
      pct: progressPct(r, d),
    };
  }
  return {
    hasBudget: false,
    remaining: "—",
    tone: "ink",
    spentOf: r.spentMinor > 0 ? `${money(r.spentMinor)} spent` : "No budget",
    pct: 0,
  };
}

export function progressPct(r: BudgetReportRow, d: CapDraft): number {
  const eff = effectiveMinor(r, d);
  return eff > 0 ? Math.min(100, (r.spentMinor / eff) * 100) : 0;
}

/** "+$230 rolled over" while carry is on and something rolled over; otherwise null. */
export function rolledOverText(r: BudgetReportRow, d: CapDraft): string | null {
  if (!d.carry || r.carryOverMinor === 0) return null;
  return `${r.carryOverMinor > 0 ? "+" : MINUS}${money(Math.abs(r.carryOverMinor))} rolled over`;
}

/** The Change row under an on roll-over switch: "+$230 rolled over · Change", or "Nothing rolled over · Change". */
export function changeRowText(r: BudgetReportRow, d: CapDraft): string {
  return `${rolledOverText(r, d) ?? "Nothing rolled over"} · Change`;
}

export function isPinned(r: BudgetReportRow, d: CapDraft): boolean {
  return r.defaultBudgetMinor > 0 && r.defaultBudgetMinor === limitMinorOf(d);
}

export interface WeeklyLine {
  leftText: string;
  tone: "good" | "zero" | "over";
  ofText: string;
  basis: string;
  pace: "on" | "ahead" | null;
}

export function weeklyLine(r: BudgetReportRow): WeeklyLine | null {
  if (!r.showWeekly || r.perWeekMinor == null || r.weekAllowanceMinor == null) return null;
  const left = r.weekAllowanceMinor - r.weekSpentMinor;
  return {
    leftText: left < 0 ? `${money(-left)} over` : `${money(left)} left`,
    tone: left < 0 ? "over" : left === 0 ? "zero" : "good",
    ofText: `of ${money(r.weekAllowanceMinor)}`,
    basis:
      r.weekStartLeftMinor != null && r.weekStartDaysLeft
        ? `from ${money(r.weekStartLeftMinor)} left over ${r.weekStartDaysLeft} ${plural(r.weekStartDaysLeft, "day", "days")}`
        : `${money(r.limitMinor ?? 0)}/mo \u2248 ${money(r.perWeekMinor)}/wk`,
    pace: r.aheadOfPace == null ? null : r.aheadOfPace ? "ahead" : "on",
  };
}

export interface PlanSummary {
  spentMinor: number;
  budgetMinor: number;
  remainingMinor: number;
  /** Spent share of the budget, capped at 100. */
  pct: number;
  status: "good" | "warn" | "over";
  overCount: number;
  /** Spent in categories without a budget this month. */
  unbudgetedMinor: number;
}

export function planSummary(rows: BudgetReportRow[], drafts: Record<number, CapDraft>): PlanSummary {
  let spent = 0;
  let budget = 0;
  let overCount = 0;
  let unbudgetedMinor = 0;
  for (const r of rows) {
    const d = drafts[r.categoryId] ?? draftOf(r);
    const eff = effectiveMinor(r, d);
    spent += r.spentMinor;
    budget += eff;
    if (capStatus(r.spentMinor, eff) === "over") overCount++;
    if (limitMinorOf(d) === 0 && r.spentMinor > 0) unbudgetedMinor += r.spentMinor;
  }
  const pct = budget > 0 ? Math.min(100, (spent / budget) * 100) : 0;
  return {
    spentMinor: spent,
    budgetMinor: budget,
    remainingMinor: budget - spent,
    pct,
    status: spent > budget ? "over" : pct >= WARN_SHARE * 100 ? "warn" : "good",
    overCount,
    unbudgetedMinor,
  };
}

/** "$53 left · $5/day" during the month; "$53 left" otherwise; "$12.50 over" past the budget. */
export function remainingLabel(s: PlanSummary, t: MonthTiming): string {
  const rem = s.remainingMinor;
  if (rem < 0) return `${money(-rem)} over`;
  const base = `${money(rem)} left`;
  if (t.isCurrent && rem > 0 && t.daysLeft > 0) {
    return `${base} · ${formatMoney(Math.floor(rem / t.daysLeft), { cents: false })}/day`;
  }
  return base;
}

export function prevMonthName(month: number): string {
  return monthName(((month + 10) % 12) + 1);
}
