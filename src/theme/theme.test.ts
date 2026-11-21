import { describe, expect, it } from "vitest";
import { budgetChoiceFor, isBudgetFamily, themeMode } from "./theme";

describe("theme helpers", () => {
  it.each([
    ["PokeDaylight", "light"],
    ["PokeMidnight", "dark"],
    ["BudgetLight", "light"],
    ["BudgetDark", "dark"],
  ] as const)("themeMode(%s) = %s", (choice, mode) => {
    expect(themeMode(choice)).toBe(mode);
  });

  it("isBudgetFamily", () => {
    expect(isBudgetFamily("BudgetLight")).toBe(true);
    expect(isBudgetFamily("BudgetDark")).toBe(true);
    expect(isBudgetFamily("PokeDaylight")).toBe(false);
    expect(isBudgetFamily("PokeMidnight")).toBe(false);
  });

  it("budgetChoiceFor", () => {
    expect(budgetChoiceFor("light")).toBe("BudgetLight");
    expect(budgetChoiceFor("dark")).toBe("BudgetDark");
  });
});
