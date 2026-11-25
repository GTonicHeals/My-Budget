import { describe, expect, it } from "vitest";
import type { CarryHistoryMonth, CarryTreatment } from "../../api/types";
import { broughtIn, monthKey, monthLabel, monthsBetween, needsPrompt, toPayload, valueOf } from "./rollover";

const fact = (year: number, month: number, over: Partial<CarryHistoryMonth> = {}): CarryHistoryMonth => ({
  year,
  month,
  budgetMinor: 10000,
  spentMinor: 4000,
  leftoverMinor: 6000,
  hasBudget: true,
  carryOn: true,
  ...over,
});

describe("rollover helpers", () => {
  it("monthLabel is the short English month and year", () => {
    expect(monthLabel({ year: 2026, month: 10 })).toBe("Oct 2026");
    expect(monthLabel({ year: 2025, month: 12 })).toBe("Dec 2025");
    expect(monthLabel({ year: 2026, month: 9 })).toBe("Sep 2026");
  });

  it("monthKey formats zero-padded", () => {
    expect(monthKey({ year: 2026, month: 3 })).toBe("2026-03");
  });

  it("monthsBetween crosses a year", () => {
    expect(monthsBetween({ year: 2025, month: 11 }, { year: 2026, month: 2 })).toEqual([
      { year: 2025, month: 11 },
      { year: 2025, month: 12 },
      { year: 2026, month: 1 },
      { year: 2026, month: 2 },
    ]);
  });

  it("monthsBetween empty when reversed", () => {
    expect(monthsBetween({ year: 2026, month: 5 }, { year: 2026, month: 4 })).toEqual([]);
  });

  it("needsPrompt only for unbudgeted spend", () => {
    expect(needsPrompt(fact(2026, 1, { hasBudget: false, spentMinor: 100 }))).toBe(true);
    expect(needsPrompt(fact(2026, 1, { hasBudget: false, spentMinor: 0 }))).toBe(false);
    expect(needsPrompt(fact(2026, 1))).toBe(false);
  });

  it("valueOf ignore is zero", () => {
    const m = fact(2026, 1, { leftoverMinor: -500 });
    expect(valueOf(m, "Ignore")).toBe(0);
    expect(valueOf(m, "Count")).toBe(-500);
  });

  it("broughtIn sums picks and auto months", () => {
    const a = fact(2026, 1, { leftoverMinor: 1000 });
    const b = fact(2026, 2, { leftoverMinor: 2000 });
    const facts = new Map([[monthKey(a), a], [monthKey(b), b]]);
    const picks = new Map<string, CarryTreatment>([[monthKey(a), "Count"], [monthKey(b), "Ignore"]]);
    const auto = [
      fact(2026, 3, { leftoverMinor: 300 }),
      fact(2026, 4, { leftoverMinor: 400, carryOn: false }),
      fact(2026, 5, { leftoverMinor: 500, hasBudget: false }),
    ];
    expect(broughtIn(picks, facts, auto)).toBe(1300);
  });

  it("broughtIn includes picks not in the loaded list", () => {
    const old = fact(2020, 1, { leftoverMinor: 777 });
    const facts = new Map([[monthKey(old), old]]);
    const picks = new Map<string, CarryTreatment>([[monthKey(old), "Count"], ["1999-01", "Count"]]);
    expect(broughtIn(picks, facts, [])).toBe(777);
  });

  it("toPayload fresh sends no months", () => {
    const picks = new Map<string, CarryTreatment>([["2026-01", "Count"]]);
    expect(toPayload("Fresh", picks, null)).toEqual({ months: [], rangeFrom: null, rangeTo: null });
  });

  it("toPayload pick sends ascending months, no range", () => {
    const picks = new Map<string, CarryTreatment>([["2026-03", "Ignore"], ["2025-12", "Count"]]);
    expect(toPayload("Pick", picks, null)).toEqual({
      months: [
        { year: 2025, month: 12, treatment: "Count" },
        { year: 2026, month: 3, treatment: "Ignore" },
      ],
      rangeFrom: null,
      rangeTo: null,
    });
  });

  it("toPayload range sends expanded months with treatments", () => {
    const picks = new Map<string, CarryTreatment>([["2026-02", "Ignore"], ["2026-01", "Count"]]);
    const range = { from: { year: 2026, month: 1 }, to: { year: 2026, month: 2 } };
    expect(toPayload("Range", picks, range)).toEqual({
      months: [
        { year: 2026, month: 1, treatment: "Count" },
        { year: 2026, month: 2, treatment: "Ignore" },
      ],
      rangeFrom: range.from,
      rangeTo: range.to,
    });
  });
});
