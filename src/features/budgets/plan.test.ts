import { describe, expect, test } from "vitest";
import { budgetReportFixture } from "../../test/fixtures";
import { monthTiming } from "../home/timing";
import {
  capStatus,
  draftOf,
  effectiveMinor,
  isChanged,
  isPinned,
  limitMinorOf,
  parseLimit,
  pinLabel,
  planSummary,
  prevMonthName,
  progressPct,
  remainingCell,
  remainingLabel,
  rowTags,
  summaryLabel,
  weeklyLine,
  type CapDraft,
} from "./plan";

const rows = budgetReportFixture().rows;
const byName = (n: string) => rows.find((r) => r.categoryName === n)!;
const groceries = byName("Groceries");
const transport = byName("Transport");
const dining = byName("Dining");
const clothing = byName("Clothing");
const gifts = byName("Gifts");
const today = new Date(2026, 10, 21);

describe("parseLimit", () => {
  test("parses blank, decimals and rejects bad input", () => {
    expect(parseLimit("")).toBe(0);
    expect(parseLimit("  ")).toBe(0);
    expect(parseLimit("12.5")).toBe(12.5);
    expect(parseLimit("-5")).toBeNull();
    expect(parseLimit("abc")).toBeNull();
  });
});

describe("drafts", () => {
  test("an untouched from-default row is not changed", () => {
    expect(isChanged(transport, draftOf(transport))).toBe(false);
  });

  test("editing the limit or carry marks the row changed", () => {
    expect(isChanged(transport, { ...draftOf(transport), limit: "120" })).toBe(true);
    expect(isChanged(dining, { ...draftOf(dining), carry: false })).toBe(true);
  });

  test("limitMinorOf treats invalid input as zero", () => {
    expect(limitMinorOf({ limit: "abc", carry: false })).toBe(0);
    expect(limitMinorOf({ limit: "12.5", carry: false })).toBe(1250);
  });

  test("effective cap adds carry-over only when carry is on", () => {
    expect(effectiveMinor(dining, draftOf(dining))).toBe(20000);
    expect(effectiveMinor(dining, { ...draftOf(dining), carry: false })).toBe(25000);
  });
});

describe("status", () => {
  test("statuses: Groceries good, Transport warn, Dining over, Clothing none", () => {
    const st = (r: typeof groceries) => capStatus(r.spentMinor, effectiveMinor(r, draftOf(r)));
    expect(st(groceries)).toBe("good");
    expect(st(transport)).toBe("warn");
    expect(st(dining)).toBe("over");
    expect(st(clothing)).toBe("none");
  });
});

describe("remaining cells", () => {
  test("remaining cells", () => {
    expect(remainingCell(groceries, draftOf(groceries))).toEqual({ tone: "good", text: "$188.00" });
    expect(remainingCell(dining, draftOf(dining))).toEqual({ tone: "over", text: "\u2212$100.00" });
    expect(remainingCell(clothing, draftOf(clothing))).toEqual({ tone: "unbudgeted", text: "No budget" });
    expect(remainingCell(gifts, draftOf(gifts))).toEqual({ tone: "none", text: "\u2014" });
  });

  test("typing 50 for Clothing makes it planned: remaining '$5.00'", () => {
    const d: CapDraft = { limit: "50", carry: false };
    expect(remainingCell(clothing, d)).toEqual({ tone: "good", text: "$5.00" });
  });

  test("exactly zero left is the zero tone", () => {
    expect(remainingCell(clothing, { limit: "45", carry: false })).toEqual({ tone: "zero", text: "$0.00" });
  });

  test("progress is capped at 100 and zero without a cap", () => {
    expect(progressPct(dining, draftOf(dining))).toBe(100);
    expect(progressPct(clothing, draftOf(clothing))).toBe(0);
    expect(progressPct(groceries, draftOf(groceries))).toBeCloseTo(68.67, 1);
  });
});

describe("tags and pin", () => {
  test("tags: Transport 'from default'; Dining '-$50.00 rolled over'", () => {
    expect(rowTags(transport)).toEqual(["from default"]);
    expect(rowTags(dining)).toEqual(["\u2212$50.00 rolled over"]);
    expect(rowTags(groceries)).toEqual([]);
  });

  test("positive carry reads '+$x rolled over'", () => {
    expect(rowTags({ ...dining, carryOverMinor: 1000 })).toEqual(["+$10.00 rolled over"]);
  });

  test("pin: Transport is pinned; typing 120 for it offers a new pin", () => {
    expect(isPinned(transport, draftOf(transport))).toBe(true);
    expect(pinLabel(transport, draftOf(transport))).toBe(
      "$100.00 is this category's default for future months. Click to clear it.",
    );
    const d = { ...draftOf(transport), limit: "120" };
    expect(isPinned(transport, d)).toBe(false);
    expect(pinLabel(transport, d)).toBe("Pin $120.00 as the monthly default for future months.");
    expect(pinLabel(clothing, draftOf(clothing))).toBe("Enter a budget, then pin it as the default for future months.");
  });
});

describe("weekly line", () => {
  test("weekly line for Groceries", () => {
    expect(weeklyLine(groceries)).toMatchObject({
      leftText: "$90.00 left",
      tone: "good",
      ofText: "of $150.00",
      basis: "from $214.29 left over 10 days",
      pace: "on",
    });
    expect(weeklyLine(groceries)!.planTitle).toBe(
      "Plan: $600.00/mo \u2248 $138.46/wk. Each week gets an even share of what\u2019s left of the month.",
    );
  });

  test("weekly line is null for rows without showWeekly", () => {
    expect(weeklyLine(transport)).toBeNull();
  });

  test("over and fallback basis", () => {
    const w = weeklyLine({ ...groceries, weekSpentMinor: 16000, weekStartLeftMinor: null, aheadOfPace: true });
    expect(w).toMatchObject({ leftText: "$10.00 over", tone: "over", basis: "$600.00/mo \u2248 $138.46/wk", pace: "ahead" });
  });
});

describe("summary", () => {
  const drafts = Object.fromEntries(rows.map((r) => [r.categoryId, draftOf(r)]));

  test("summary over all rows", () => {
    expect(planSummary(rows, drafts)).toMatchObject({
      spentMinor: 84700,
      budgetMinor: 90000,
      remainingMinor: 5300,
      pctRounded: 94,
      status: "warn",
      overCount: 1,
      unbudgetedCount: 1,
      unbudgetedMinor: 4500,
    });
  });

  test("labels", () => {
    const s = planSummary(rows, drafts);
    const t = monthTiming(2026, 11, today);
    expect(summaryLabel(t, 11)).toBe("Spent so far this month");
    expect(remainingLabel(s, t)).toBe("$53.00 left \u00b7 about $5.30/day");
    const oct = monthTiming(2026, 10, today);
    expect(summaryLabel(oct, 10)).toBe("Spent in October");
    expect(remainingLabel(s, oct)).toBe("$53.00 left");
    expect(summaryLabel(monthTiming(2026, 12, today), 12)).toBe("Spent so far");
  });

  test("prevMonthName wraps", () => {
    expect(prevMonthName(1)).toBe("December");
    expect(prevMonthName(11)).toBe("October");
  });
});
