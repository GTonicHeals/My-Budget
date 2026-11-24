import { describe, expect, it } from "vitest";
import type { BudgetMonth, BudgetMonthRow } from "../../api/types";
import { emptyMonthFixture, monthFixture } from "../../test/fixtures";
import { pickInsight as pick, type Insight } from "./insight";
import { monthTiming } from "./timing";

const pickInsight = (m: BudgetMonth, t: Parameters<typeof pick>[1]) => pick(m, t)!;
const text = (i: Insight) => i.body.map((p) => (typeof p === "string" ? p : p.bold)).join("");
const current = monthTiming(2026, 11, new Date(2026, 10, 21));
const past = monthTiming(2026, 10, new Date(2026, 10, 21));

function withRows(map: (r: BudgetMonthRow) => BudgetMonthRow): BudgetMonth {
  const base = monthFixture();
  return { ...base, groups: base.groups.map((g) => ({ ...g, categories: g.categories.map(map) })) };
}
/** Every row calm: no Over, no Unbudgeted, nothing near its budget. */
const calm = (r: BudgetMonthRow): BudgetMonthRow =>
  r.status === "Over" || r.status === "Unbudgeted"
    ? { ...r, status: "Good", hasBudget: true, budgetMinor: 100000, spentMinor: 1000, leftMinor: 99000 }
    : { ...r, status: "Good", spentMinor: 0, leftMinor: r.budgetMinor };

describe("pickInsight", () => {
  it("over: names worst row, overage, and raise net of carry-over (worked example)", () => {
    const i = pickInsight(monthFixture(), current);
    // Dining: spent 29000, carry -3000, budget 22000, left -7000.
    // raise = ceil((29000 - (-3000)) / 100) = 320 whole dollars.
    expect(i.kind).toBe("over");
    expect(i.title).toBe("Over budget");
    expect(text(i)).toBe("Dining is $70 over its $220 budget.");
    expect(i.raise).toEqual({ categoryId: 5, amountDollars: 320, label: "Raise budget to $320 (−$30 rolled over)" });
    expect(i.viewCategoryId).toBe(5);
  });

  it("rounds the raise up to the next whole dollar", () => {
    const m = withRows((r) => (r.categoryId === 5 ? { ...r, spentMinor: 29050, carryOverMinor: 0, leftMinor: -4050 } : r));
    expect(pickInsight(m, current).raise?.amountDollars).toBe(291);
  });

  it("two over rows: body ends with the other-category note", () => {
    const m = withRows((r) => (r.categoryId === 3 ? { ...r, status: "Over", leftMinor: -100 } : r));
    expect(text(pickInsight(m, current))).toMatch(/and 1 other category is over too\.$/);
  });

  it("three over rows: plural note", () => {
    const m = withRows((r) => (r.categoryId === 3 || r.categoryId === 4 ? { ...r, status: "Over", leftMinor: -100 } : r));
    expect(text(pickInsight(m, current))).toMatch(/and 2 other categories are over too\.$/);
  });

  it("unbudgeted spend when nothing is over", () => {
    const m = withRows((r) => (r.status === "Over" ? { ...r, status: "Good" } : r));
    const i = pickInsight(m, current);
    expect(i.kind).toBe("unbudgeted");
    expect(i.title).toBe("Spending without a budget");
    expect(i.raise).toEqual({ categoryId: 7, amountDollars: 62, label: "Budget $62 for Clothing" });
    expect(text(i)).toBe("$62 went to Clothing with no budget set.");
  });

  it("pace: day 10 of 30 with 60% spent", () => {
    const t = monthTiming(2026, 11, new Date(2026, 10, 10)); // 21 days left of 30, frac 0.3
    const m = withRows((r) => (r.categoryId === 3 ? { ...calm(r), spentMinor: 36000, leftMinor: 24000 } : calm(r)));
    const i = pickInsight(m, t);
    expect(i.kind).toBe("pace");
    expect(i.title).toBe("Spending ahead of pace");
    expect(text(i)).toBe("Groceries is 60% used with 21 days left. About $11/day keeps it on budget.");
    expect(i.raise).toBeUndefined();
  });

  it("no pace insight for a past month", () => {
    const m = withRows((r) => (r.categoryId === 3 ? { ...calm(r), spentMinor: 36000, leftMinor: 24000 } : calm(r)));
    expect(pick(m, past)).toBeNull();
  });

  it("empty month: no insight (the hero carries the setup action)", () => {
    expect(pick(emptyMonthFixture(), current)).toBeNull();
  });

  it("all fine: no insight", () => {
    expect(pick(withRows(calm), current)).toBeNull();
    expect(pick(withRows(calm), past)).toBeNull();
  });
});
