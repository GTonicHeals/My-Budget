import { describe, expect, test } from "vitest";
import { recurringFixture } from "../../../test/fixtures";
import { allocLabel, FREQ_LABEL, monthlyMinor, recurringKpis, relativeDue } from "./recurring";

const today = new Date(2026, 10, 21);

describe("recurring helpers", () => {
  test("FREQ_LABEL", () => {
    expect(FREQ_LABEL.BiWeekly).toBe("Bi-weekly");
    expect(FREQ_LABEL.Weekly).toBe("Weekly");
  });

  test("monthlyMinor mirrors the server rounding", () => {
    expect(monthlyMinor(100000, "Weekly")).toBe(433333);
    expect(monthlyMinor(100000, "BiWeekly")).toBe(216667);
    expect(monthlyMinor(5000, "Monthly")).toBe(5000);
    expect(monthlyMinor(120000, "Annually")).toBe(10000);
  });

  test("relativeDue", () => {
    expect(relativeDue("2026-11-19", today)).toBe("overdue");
    expect(relativeDue("2026-11-21", today)).toBe("today");
    expect(relativeDue("2026-11-22", today)).toBe("tomorrow");
    expect(relativeDue("2026-11-25", today)).toBe("in 4 days");
    expect(relativeDue("2026-12-05", today)).toBe("in 14 days");
    expect(relativeDue("2026-12-06", today)).toBeNull();
  });

  test("allocLabel", () => {
    const [salary, internet] = recurringFixture().items;
    expect(allocLabel(salary)).toBe("10%");
    expect(allocLabel(internet)).toBeNull();
    expect(allocLabel({ ...salary, savingsAllocationAmountMinor: 5000, savingsAllocationPercentage: null })).toBe("$50.00");
  });

  test("recurringKpis counts active items only", () => {
    expect(recurringKpis(recurringFixture().items)).toEqual({
      inflowMinor: 541667,
      outflowMinor: 38000,
      activeCount: 3,
      nextDue: "2026-11-19",
    });
    expect(recurringKpis([])).toEqual({ inflowMinor: 0, outflowMinor: 0, activeCount: 0, nextDue: null });
  });
});
