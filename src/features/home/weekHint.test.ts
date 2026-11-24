import { describe, expect, it } from "vitest";
import { budgetReportFixture } from "../../test/fixtures";
import type { BudgetReportRow } from "../../api/types";
import { weekHints } from "./weekHint";

const groceries = (over: Partial<BudgetReportRow> = {}) => ({ ...budgetReportFixture().rows[0], ...over });

describe("weekHints", () => {
  it("shows this week's spend against its allowance, what's left and the pace", () => {
    const hints = weekHints([groceries()]);
    expect(hints.get(3)).toEqual({ text: "This week $60 of $150 · $90 left · on pace", tone: "good" });
  });

  it("flags spending that runs ahead of the week", () => {
    expect(weekHints([groceries({ aheadOfPace: true })]).get(3)).toEqual({
      text: "This week $60 of $150 · $90 left · ahead of pace",
      tone: "warn",
    });
  });

  it("an overspent week reads over in over tone", () => {
    const hints = weekHints([groceries({ weekSpentMinor: 80000, weekAllowanceMinor: 23333, aheadOfPace: null })]);
    expect(hints.get(3)).toEqual({ text: "This week $800 of $233.33 · $566.67 over", tone: "over" });
  });

  it("skips categories without the weekly view or without a weekly allowance", () => {
    const hints = weekHints([
      groceries({ categoryId: 8, showWeekly: false }),
      groceries({ categoryId: 9, weekAllowanceMinor: null, perWeekMinor: null }),
    ]);
    expect(hints.size).toBe(0);
  });
});
