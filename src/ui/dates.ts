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
