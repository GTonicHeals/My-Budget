/**
 * Spent share of a budget at which it turns amber ("At risk"). Mirrors the server's
 * `BudgetMonthRow.WarnRatio`, which sets the `Warn` status the Home rows use, so the Home
 * hero, Budgets rows and Budgets summary all agree with it.
 */
export const WARN_SHARE = 0.8;
