import type { ThemeChoice } from "../api/types";

export type ThemeMode = "light" | "dark";

const CHOICES: readonly ThemeChoice[] = ["PokeDaylight", "PokeMidnight", "BudgetLight", "BudgetDark"];

export function themeMode(c: ThemeChoice): ThemeMode {
  return c === "PokeMidnight" || c === "BudgetDark" ? "dark" : "light";
}

export function isBudgetFamily(c: ThemeChoice): boolean {
  return c === "BudgetLight" || c === "BudgetDark";
}

export function budgetChoiceFor(mode: ThemeMode): ThemeChoice {
  return mode === "dark" ? "BudgetDark" : "BudgetLight";
}

/** Reads the server-seeded pm-theme cookie; null when absent or unrecognised. */
export function readThemeCookie(): ThemeChoice | null {
  const m = document.cookie.match(/(?:^|;\s*)pm-theme=([^;]*)/);
  const v = m ? decodeURIComponent(m[1]) : null;
  return CHOICES.find((c) => c === v) ?? null;
}
