import { describe, expect, it } from "vitest";
import { monthTiming } from "./timing";

describe("monthTiming", () => {
  it("reports the current month with days left including today", () => {
    expect(monthTiming(2026, 11, new Date(2026, 10, 21))).toMatchObject({
      isCurrent: true,
      isPast: false,
      isFuture: false,
      daysInMonth: 30,
      daysLeft: 10,
    });
  });

  it("counts the last day of the month as one day left", () => {
    expect(monthTiming(2026, 11, new Date(2026, 10, 30))).toMatchObject({ daysLeft: 1 });
  });

  it("gives a fraction of elapsed days that agrees with daysLeft", () => {
    const t = monthTiming(2026, 11, new Date(2026, 10, 21));
    expect(t.frac).toBeCloseTo(20 / 30);
    expect(t.frac).toBeCloseTo((t.daysInMonth - t.daysLeft) / t.daysInMonth);
  });

  it("knows February of a leap year has 29 days", () => {
    expect(monthTiming(2028, 2, new Date(2028, 1, 1))).toMatchObject({ daysInMonth: 29 });
  });

  it("treats a past month as complete with no days left", () => {
    expect(monthTiming(2026, 10, new Date(2026, 10, 21))).toMatchObject({
      isCurrent: false,
      isPast: true,
      isFuture: false,
      daysLeft: 0,
      frac: 1,
    });
  });

  it("treats a future month as unstarted with all days left", () => {
    expect(monthTiming(2026, 12, new Date(2026, 10, 21))).toMatchObject({
      isCurrent: false,
      isPast: false,
      isFuture: true,
      daysInMonth: 31,
      daysLeft: 31,
      frac: 0,
    });
  });

  it("compares across year boundaries", () => {
    expect(monthTiming(2025, 12, new Date(2026, 0, 5))).toMatchObject({ isPast: true });
    expect(monthTiming(2027, 1, new Date(2026, 11, 31))).toMatchObject({ isFuture: true });
  });

  it("rejects a month outside 1-12", () => {
    expect(() => monthTiming(2026, 0, new Date(2026, 10, 21))).toThrow(RangeError);
    expect(() => monthTiming(2026, 13, new Date(2026, 10, 21))).toThrow(RangeError);
  });
});
