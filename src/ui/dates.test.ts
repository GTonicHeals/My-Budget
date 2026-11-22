import { afterEach, describe, expect, test, vi } from "vitest";
import { formatMediumDate, isoDate, monthBounds, todayIso } from "./dates";

describe("dates", () => {
  afterEach(() => vi.useRealTimers());

  test("isoDate formats a local date", () => {
    expect(isoDate(new Date(2026, 0, 5))).toBe("2026-01-05");
  });

  test("todayIso uses the local date", () => {
    vi.useFakeTimers({ toFake: ["Date"] });
    vi.setSystemTime(new Date(2026, 10, 21, 23, 59));
    expect(todayIso()).toBe("2026-11-21");
  });

  test("monthBounds handles leap years and 30/31-day months", () => {
    expect(monthBounds(2028, 2)).toEqual({ from: "2028-02-01", to: "2028-02-29" });
    expect(monthBounds(2026, 2)).toEqual({ from: "2026-02-01", to: "2026-02-28" });
    expect(monthBounds(2026, 11)).toEqual({ from: "2026-11-01", to: "2026-11-30" });
  });

  test("formatMediumDate", () => {
    expect(formatMediumDate("2026-11-03")).toBe("Nov 3, 2026");
  });
});
