const SHORT = new Intl.DateTimeFormat("en-CA", { month: "short", day: "numeric" });
const LONG_MONTH = new Intl.DateTimeFormat("en-CA", { month: "long" });

/** Parses the date part of "yyyy-MM-dd" (an optional time part is ignored) as a local date. */
export function parseLocalDate(s: string): Date {
  const [y, m, d] = s.slice(0, 10).split("-").map(Number);
  return new Date(y, m - 1, d);
}

/** "Dec 1" */
export function formatShortDate(s: string): string {
  return SHORT.format(parseLocalDate(s)).replace(/\.$/, "");
}

/** "November" for a 1-based month. */
export function monthName(month: number): string {
  return LONG_MONTH.format(new Date(2000, month - 1, 1));
}

const MEDIUM = new Intl.DateTimeFormat("en-US", { month: "short", day: "numeric", year: "numeric" });

/** "Nov 3, 2026" */
export function formatMediumDate(s: string): string {
  return MEDIUM.format(parseLocalDate(s));
}

function pad2(n: number): string {
  return String(n).padStart(2, "0");
}

/** Local "yyyy-MM-dd". */
export function isoDate(d: Date): string {
  return `${d.getFullYear()}-${pad2(d.getMonth() + 1)}-${pad2(d.getDate())}`;
}

export function todayIso(): string {
  return isoDate(new Date());
}

/** First and last day of a 1-based month as "yyyy-MM-dd". */
export function monthBounds(year: number, month: number): { from: string; to: string } {
  return { from: isoDate(new Date(year, month - 1, 1)), to: isoDate(new Date(year, month, 0)) };
}
