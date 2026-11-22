import type {
  CategorySpend,
  MonthPace,
  PaceStatus,
  ReportTrendPoint,
  SpendingAnalysis,
} from "../../api/types";
import { monthName } from "../../ui/dates";
import { formatMoney, formatMoneyCompact, plural } from "../../ui/format";
import { OTHER_COLOR, seriesColor } from "../../ui/series";
import { stackCategories } from "../home/stack";

const MINUS = "−";
/** Money with a U+2212 minus when negative (never a leading "+"). */
export function minusMoney(minor: number): string {
  return minor < 0 ? `${MINUS}${formatMoney(Math.abs(minor))}` : formatMoney(minor);
}

const SHORT_MONTHS = ["Jan", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec"];

export function parseMonths(raw: string | null): 3 | 6 | 12 {
  return raw === "3" ? 3 : raw === "12" ? 12 : 6;
}

export function parseView(raw: string | null): "category" | "month" {
  return raw === "month" ? "month" : "category";
}

function monthLabel(p: ReportTrendPoint): string {
  return `${SHORT_MONTHS[p.month - 1]} ${p.year}`;
}

/** "Jun 2026 – Nov 2026", or "" when the window is empty. */
export function windowLabel(trend: ReportTrendPoint[]): string {
  if (trend.length === 0) return "";
  return `${monthLabel(trend[0])} – ${monthLabel(trend[trend.length - 1])}`;
}

/** Activity link for a category, starting at the first month of the window. */
export function categoryHref(categoryId: number, trend: ReportTrendPoint[]): string {
  const base = `/activity?categoryId=${categoryId}`;
  if (trend.length === 0) return base;
  const { year, month } = trend[0];
  return `${base}&from=${year}-${String(month).padStart(2, "0")}-01`;
}

export interface KpiTile {
  label: string;
  value: string;
  meta: string;
  tone: "up" | "down" | null;
}

export function kpiTiles(d: SpendingAnalysis): KpiTile[] {
  const s = d.summary;
  const rate = s.savingsRatePct;
  const rateMeta =
    s.incomeMinor <= 0 ? "no income logged" : rate >= 20 ? "healthy" : rate >= 0 ? "building up" : "spending > income";
  return [
    { label: "Spent", value: formatMoney(s.spentMinor), meta: `last ${d.months} months`, tone: null },
    {
      label: "Avg / month",
      value: s.avgMonthlySpendMinor === null ? "—" : formatMoney(s.avgMonthlySpendMinor),
      meta:
        s.avgMonthlySpendMinor === null
          ? "not enough history yet"
          : `over ${s.avgMonths} full ${plural(s.avgMonths, "month", "months")}`,
      tone: null,
    },
    { label: "Savings rate", value: rate < 0 ? `${MINUS}${Math.abs(rate)}%` : `${rate}%`, meta: rateMeta, tone: rate >= 0 ? "up" : "down" },
    {
      label: "Net kept",
      value: minusMoney(s.netMinor),
      meta: s.netMinor >= 0 ? `income ${MINUS} spending` : "overspent",
      tone: s.netMinor >= 0 ? "up" : "down",
    },
  ];
}

export interface PaceNote {
  text: string;
  tone: "bad" | "ok";
}

export interface PaceView {
  hint: string;
  empty: boolean;
  label: string;
  bigMinor: number;
  sub: string;
  notes: PaceNote[];
  spentPct: number;
  projectedPct: number;
  budgetPct: number | null;
  usualPct: number | null;
}

function diffNote(projected: number, target: number, noun: string): PaceNote {
  const diff = projected - target;
  return diff > 0
    ? { text: `${formatMoney(diff)} over ${noun}`, tone: "bad" }
    : { text: `${formatMoney(Math.abs(diff))} under ${noun}`, tone: "ok" };
}

export function paceView(p: MonthPace): PaceView {
  const left = p.daysInMonth - p.dayOfMonth;
  const flat = left > 0 && p.projectedMinor <= p.spentMinor;
  const usual = p.usualMinor ?? 0;
  const notes: PaceNote[] = [];
  if (p.budgetedMinor > 0) notes.push(diffNote(p.projectedMinor, p.budgetedMinor, "budget"));
  if (usual > 0) notes.push(diffNote(p.projectedMinor, usual, "your usual"));
  const scale = Math.max(p.projectedMinor, p.budgetedMinor, usual, p.spentMinor, 1) * 1.08;
  const pct = (v: number) => (v / scale) * 100;
  return {
    hint:
      `Day ${p.dayOfMonth} of ${p.daysInMonth}` + (left > 0 ? ` · ${left} ${plural(left, "day", "days")} left` : ""),
    empty: !p.spentMinor && !p.usualMinor && !p.budgetedMinor,
    label: left <= 0 ? "Month-end" : flat ? "Month-end so far" : "Projected month-end",
    bigMinor: p.projectedMinor,
    sub: flat ? "no further spending projected yet" : `${formatMoney(p.spentMinor)} spent so far`,
    notes,
    spentPct: pct(p.spentMinor),
    projectedPct: pct(p.projectedMinor),
    budgetPct: p.budgetedMinor > 0 ? pct(p.budgetedMinor) : null,
    usualPct: usual > 0 ? pct(usual) : null,
  };
}

export const PACE_LABEL: Record<PaceStatus, string> = {
  Over: "Over",
  AtLimit: "At limit",
  AtRisk: "At risk",
  OnTrack: "On track",
};

export const PACE_TONE: Record<PaceStatus, "over" | "warn" | "good"> = {
  Over: "over",
  AtLimit: "warn",
  AtRisk: "warn",
  OnTrack: "good",
};

export interface PaceRow {
  categoryId: number;
  name: string;
  color: string;
  spentPct: number;
  projectedPct: number;
  capPct: number;
  spentText: string;
  budgetText: string;
  status: PaceStatus;
}

export function paceRows(p: MonthPace, colors: Map<number, string>): PaceRow[] {
  return p.categories.slice(0, 6).map((c) => {
    const max = Math.max(c.budgetMinor, c.projectedMinor, 1);
    return {
      categoryId: c.categoryId,
      name: c.name,
      color: colors.get(c.categoryId) ?? OTHER_COLOR,
      spentPct: (Math.min(c.spentMinor, max) / max) * 100,
      projectedPct: (Math.min(c.projectedMinor, max) / max) * 100,
      capPct: (c.budgetMinor / max) * 100,
      spentText: formatMoney(c.spentMinor),
      budgetText: `/ ${formatMoney(c.budgetMinor)}`,
      status: c.status,
    };
  });
}

export interface Chip {
  text: string;
  /** Words instead of glyphs, for accessible names. */
  plainText: string;
  tone: "up" | "down" | "flat" | "none";
  title: string | null;
}

export function changeChip(c: CategorySpend, baselineReady: boolean): Chip {
  const n = c.changePct;
  if (n === null) {
    return baselineReady
      ? { text: "new", plainText: "new", tone: "none", title: null }
      : { text: "—", plainText: "no change data", tone: "none", title: "Needs 3 months of history" };
  }
  const text = n > 0 ? `▲ ${n}% vs avg` : n < 0 ? `▼ ${Math.abs(n)}% vs avg` : "0% vs avg";
  const plainText = n > 0 ? `up ${n}% vs avg` : n < 0 ? `down ${Math.abs(n)}% vs avg` : "0% vs avg";
  return {
    text,
    plainText,
    tone: n > 10 ? "up" : n < -10 ? "down" : "flat",
    title: `Last month ${formatMoney(c.lastMonthMinor)} vs your average ${formatMoney(c.baselineMinor)}`,
  };
}

export interface SplitSegment {
  key: string;
  name: string;
  valueMinor: number;
  pct: number;
  color: string;
}

/** This month's spending split across the top categories plus "Other" (each series' last value). */
export function splitModel(categories: CategorySpend[]): { totalMinor: number; segments: SplitSegment[] } {
  const series = stackCategories(categories).map((s, i) => ({
    key: s.key,
    name: s.name,
    valueMinor: s.values[s.values.length - 1] ?? 0,
    color: seriesColor(i, s.key),
  }));
  const totalMinor = series.reduce((sum, s) => sum + s.valueMinor, 0);
  if (totalMinor <= 0) return { totalMinor: 0, segments: [] };
  return {
    totalMinor,
    segments: series
      .filter((s) => s.valueMinor > 0)
      .map((s) => ({ ...s, pct: Math.round((s.valueMinor / totalMinor) * 100) })),
  };
}

export function asOfMonthName(asOf: string): string {
  return monthName(Number(asOf.slice(5, 7)));
}

const DAYS = ["Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Saturday", "Sunday"];

export interface WeekdayBar {
  short: string;
  full: string;
  valueMinor: number;
  heightPct: number;
  top: boolean;
}

export function weekdayModel(avg: number[]): { empty: boolean; bars: WeekdayBar[]; topFull: string; topMinor: number } {
  const max = Math.max(0, ...avg);
  const topIdx = avg.indexOf(max);
  const bars = DAYS.map((full, i) => {
    const v = avg[i] ?? 0;
    return {
      short: full.slice(0, 3),
      full,
      valueMinor: v,
      heightPct: Math.max(max > 0 ? (v / max) * 100 : 0, v ? 4 : 1),
      top: max > 0 && i === topIdx,
    };
  });
  return { empty: max === 0, bars, topFull: max === 0 ? "" : `${DAYS[topIdx]}s`, topMinor: max };
}

export function netLabel(incomeMinor: number, expenseMinor: number): string {
  const net = incomeMinor - expenseMinor;
  return net >= 0 ? `+${formatMoneyCompact(net)}` : formatMoneyCompact(net);
}
