const MINUS = "\u2212";

const withCents = new Intl.NumberFormat("en-CA", {
  style: "currency",
  currency: "CAD",
  currencyDisplay: "narrowSymbol",
});

const wholeDollars = new Intl.NumberFormat("en-CA", {
  style: "currency",
  currency: "CAD",
  currencyDisplay: "narrowSymbol",
  minimumFractionDigits: 0,
  maximumFractionDigits: 0,
});

export interface MoneyFormatOptions {
  /** Show cents (default true). false rounds to whole dollars; "auto" shows cents only when the amount has them. */
  cents?: boolean | "auto";
  /** Prefix non-zero values with "+" or U+2212 minus. Zero never gets a sign. */
  sign?: boolean;
}

/** Formats integer minor units (cents) as en-CA dollars, e.g. 124018 -> "$1,240.18". */
export function formatMoney(minor: number, opts: MoneyFormatOptions = {}): string {
  const { cents: centsOpt = true, sign = false } = opts;
  const cents = centsOpt === "auto" ? minor % 100 !== 0 : centsOpt;
  const absDollars = Math.abs(minor) / 100;
  const shown = cents ? absDollars : Math.round(absDollars);
  if (shown === 0) return cents ? withCents.format(0) : wholeDollars.format(0);
  const body = cents ? withCents.format(absDollars) : wholeDollars.format(shown);
  if (minor < 0) return (sign ? MINUS : "-") + body;
  return (sign ? "+" : "") + body;
}

/** Whole dollars, e.g. 275900 -> "$2,759". */
export function formatMoneyShort(minor: number): string {
  return formatMoney(minor, { cents: false });
}

/** Compact whole-dollar label for axes and bars, e.g. 740000 -> "$7.4k", -30000 -> "−$300". */
export function formatMoneyCompact(minor: number): string {
  const v = Math.round(Math.abs(minor) / 100);
  const body =
    v >= 1000 ? "$" + (v / 1000).toFixed(v >= 10000 ? 0 : 1).replace(/\.0$/, "") + "k" : "$" + v;
  return minor < 0 && v !== 0 ? MINUS + body : body;
}

/**
 * Typed decimal text with a comma separator turned into a dot. Comma-locale phone keypads
 * (e.g. iOS fr-CA) only offer ",", so amount inputs are type="text" and pass values through this.
 */
export function normalizeDecimal(raw: string): string {
  return raw.replace(/,/g, ".");
}

/** Parses a decimal-dollar form value. Trimmed; comma decimals allowed; blank or non-finite gives null. */
export function parseDollars(raw: string): number | null {
  const t = normalizeDecimal(raw.trim());
  if (t === "") return null;
  const n = Number(t);
  return Number.isFinite(n) ? n : null;
}

/** parseDollars, but only values above zero. */
export function parsePositiveDollars(raw: string): number | null {
  const n = parseDollars(raw);
  return n !== null && n > 0 ? n : null;
}

/** Returns the singular word only when n is exactly 1; the caller prints the number. */
export function plural(n: number, one: string, many: string): string {
  return n === 1 ? one : many;
}

/** First letter of each word, up to two, upper-cased; a middle dot when there is none. */
export function initialsOf(name: string): string {
  const letters = name
    .trim()
    .split(/\s+/)
    .map((w) => w.match(/[\p{L}\p{N}]/u)?.[0])
    .filter(Boolean)
    .slice(0, 2)
    .join("")
    .toUpperCase();
  return letters || "\u00b7";
}
