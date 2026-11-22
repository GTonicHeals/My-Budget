// Bookmarks and links from the old /app SPA arrive as /money#<view> (the browser keeps the
// fragment across the server redirect). Unknown views are ignored.
export const LEGACY_HASH: Readonly<Record<string, string>> = Object.freeze({
  dashboard: "/",
  txns: "/activity",
  recurring: "/activity/recurring",
  budgets: "/budgets",
  envelopes: "/budgets/categories",
  savings: "/goals",
  debts: "/debts",
  accounts: "/accounts",
  vault: "/vault",
  family: "/family",
  reports: "/analyze",
  settings: "/settings",
  changelog: "/whats-new",
  bugreport: "/report-bug",
});

export function legacyHashRoute(hash: string): string | null {
  const key = hash.replace(/^#/, "").toLowerCase();
  return Object.prototype.hasOwnProperty.call(LEGACY_HASH, key)
    ? LEGACY_HASH[key]
    : null;
}
