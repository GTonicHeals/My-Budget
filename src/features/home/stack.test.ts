import { describe, expect, it } from "vitest";
import { reportsFixture } from "../../test/fixtures";
import { stackCategories } from "./stack";

describe("stackCategories", () => {
  it("keeps the top 5 and sums the rest into Other", () => {
    const cats = reportsFixture(6).categories;
    const s = stackCategories(cats);
    expect(s).toHaveLength(6);
    expect(s.map((x) => x.name).slice(0, 2)).toEqual(["Groceries", "Dining"]);
    const last = s[5];
    expect(last).toMatchObject({ key: "other", name: "Other" });
    const sorted = [...cats].sort((a, b) => b.totalMinor - a.totalMinor || a.name.localeCompare(b.name));
    const tail = sorted.slice(5);
    expect(last.values).toEqual(tail[0].monthlyMinor.map((v, i) => v + tail[1].monthlyMinor[i]));
  });

  it("omits Other with 5 or fewer categories", () => {
    const s = stackCategories(reportsFixture(6).categories.slice(0, 3));
    expect(s).toHaveLength(3);
    expect(s.some((x) => x.key === "other")).toBe(false);
  });

  it("returns [] for no categories", () => {
    expect(stackCategories([])).toEqual([]);
  });

  it("breaks ties by name", () => {
    const base = reportsFixture(3).categories[0];
    const mk = (n: string, id: number) => ({ ...base, categoryId: id, name: n, totalMinor: 100, monthlyMinor: [1, 1, 1] });
    expect(stackCategories([mk("B", 1), mk("A", 2)]).map((x) => x.name)).toEqual(["A", "B"]);
  });
});
