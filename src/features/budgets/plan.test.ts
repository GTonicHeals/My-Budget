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
  planSummary,
  prevMonthName,
  progressPct,
  remainingLabel,
  rolledOverText,
  rowView,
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

describe("row view", () => {
  const view = (r: typeof groceries, d: CapDraft = draftOf(r)) => rowView(r, d);

  test("remaining reads left/over with auto cents; tone only on warn and over", () => {
    expect(view(groceries)).toMatchObject({ hasBudget: true, remaining: "$188 left", tone: "ink", spentOf: "$412 of $600" });
    expect(view(transport)).toMatchObject({ remaining: "$10 left", tone: "warn", spentOf: "$90 of $100" });
    expect(view(dining)).toMatchObject({ remaining: "$100 over", tone: "over", spentOf: "$300 of $200" });
  });

  test("no budget shows a dash; secondary is the spend or 'No budget'", () => {
    expect(view(clothing)).toMatchObject({ hasBudget: false, remaining: "—", tone: "ink", spentOf: "$45 spent" });
    expect(view(gifts)).toMatchObject({ hasBudget: false, remaining: "—", spentOf: "No budget" });
  });

  test("typing 50 for Clothing makes it planned: '$5 left', warn", () => {
    expect(view(clothing, { limit: "50", carry: false })).toMatchObject({ hasBudget: true, remaining: "$5 left", tone: "warn" });
  });

  test("cents show only when the amount has them", () => {
    expect(view(groceries, { limit: "600.5", carry: false }).spentOf).toBe("$412 of $600.50");
  });

  test("progress is capped at 100 and zero without a cap", () => {
    expect(progressPct(dining, draftOf(dining))).toBe(100);
    expect(progressPct(clothing, draftOf(clothing))).toBe(0);
    expect(progressPct(groceries, draftOf(groceries))).toBeCloseTo(68.67, 1);
    expect(view(groceries).pct).toBeCloseTo(68.67, 1);
  });
});

describe("rolled over and pin", () => {
  test("rolled over follows the carry draft and signs the amount", () => {
    expect(rolledOverText(dining, draftOf(dining))).toBe("−$50 rolled over");
    expect(rolledOverText({ ...dining, carryOverMinor: 23000 }, draftOf(dining))).toBe("+$230 rolled over");
    expect(rolledOverText(dining, { ...draftOf(dining), carry: false })).toBeNull();
    expect(rolledOverText(groceries, draftOf(groceries))).toBeNull();
  });

  test("pin: Transport is pinned; typing 120 for it is not", () => {
    expect(isPinned(transport, draftOf(transport))).toBe(true);
    expect(isPinned(transport, { ...draftOf(transport), limit: "120" })).toBe(false);
    expect(isPinned(clothing, draftOf(clothing))).toBe(false);
  });
});

describe("weekly line", () => {
  test("weekly line for Groceries", () => {
    expect(weeklyLine(groceries)).toEqual({
      leftText: "$90 left",
      tone: "good",
      ofText: "of $150",
      basis: "from $214.29 left over 10 days",
      pace: "on",
    });
  });

  test("weekly line is null for rows without showWeekly", () => {
    expect(weeklyLine(transport)).toBeNull();
  });

  test("over and fallback basis", () => {
    const w = weeklyLine({ ...groceries, weekSpentMinor: 16000, weekStartLeftMinor: null, aheadOfPace: true });
    expect(w).toMatchObject({ leftText: "$10 over", tone: "over", basis: "$600/mo ≈ $138.46/wk", pace: "ahead" });
  });
});

describe("summary", () => {
  const drafts = Object.fromEntries(rows.map((r) => [r.categoryId, draftOf(r)]));

  test("summary over all rows", () => {
    expect(planSummary(rows, drafts)).toMatchObject({
      spentMinor: 84700,
      budgetMinor: 90000,
      remainingMinor: 5300,
      status: "warn",
      overCount: 1,
      unbudgetedMinor: 4500,
    });
  });

  test("remaining label: left with a per-day pace this month, plain otherwise, over when negative", () => {
    const s = planSummary(rows, drafts);
    expect(remainingLabel(s, monthTiming(2026, 11, today))).toBe("$53 left \u00b7 $5/day");
    expect(remainingLabel(s, monthTiming(2026, 10, today))).toBe("$53 left");
    expect(remainingLabel({ ...s, remainingMinor: -1250 }, monthTiming(2026, 11, today))).toBe("$12.50 over");
  });

  test("prevMonthName wraps", () => {
    expect(prevMonthName(1)).toBe("December");
    expect(prevMonthName(11)).toBe("October");
  });
});
