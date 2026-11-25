import type { CarryHistoryMonth, CarryMode, CarryPick, CarryTreatment, YearMonth } from "../../api/types";

export const monthKey = (m: YearMonth): string => `${m.year}-${String(m.month).padStart(2, "0")}`;

const SHORT_MONTHS = ["Jan", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec"];

/** "Oct 2026" */
export const monthLabel = (m: YearMonth): string => `${SHORT_MONTHS[m.month - 1]} ${m.year}`;

export const parseKey = (k: string): YearMonth => {
  const [y, m] = k.split("-");
  return { year: Number(y), month: Number(m) };
};

export function monthsBetween(from: YearMonth, to: YearMonth): YearMonth[] {
  const start = from.year * 12 + from.month - 1;
  const end = to.year * 12 + to.month - 1;
  const out: YearMonth[] = [];
  for (let i = start; i <= end; i++) out.push({ year: Math.floor(i / 12), month: (i % 12) + 1 });
  return out;
}

export function needsPrompt(m: CarryHistoryMonth): boolean {
  return !m.hasBudget && m.spentMinor > 0;
}

export function valueOf(m: CarryHistoryMonth, t: CarryTreatment): number {
  return t === "Count" ? m.leftoverMinor : 0;
}

export type Picks = ReadonlyMap<string, CarryTreatment>;

export function broughtIn(picks: Picks, facts: ReadonlyMap<string, CarryHistoryMonth>, auto: CarryHistoryMonth[]): number {
  let total = 0;
  for (const [key, treatment] of picks) {
    const f = facts.get(key);
    if (f) total += valueOf(f, treatment);
  }
  for (const m of auto) if (m.hasBudget && m.carryOn) total += m.leftoverMinor;
  return total;
}

export function toPayload(
  mode: CarryMode,
  picks: Picks,
  range: { from: YearMonth; to: YearMonth } | null,
): { months: CarryPick[]; rangeFrom: YearMonth | null; rangeTo: YearMonth | null } {
  if (mode === "Fresh") return { months: [], rangeFrom: null, rangeTo: null };
  const months = [...picks]
    .map(([k, treatment]) => ({ ...parseKey(k), treatment }))
    .sort((a, b) => a.year - b.year || a.month - b.month);
  if (mode === "Range" && range) return { months, rangeFrom: range.from, rangeTo: range.to };
  return { months, rangeFrom: null, rangeTo: null };
}
