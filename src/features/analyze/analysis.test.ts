import { describe, expect, test } from "vitest";
import { emptyReportsFixture, reportsFixture, youngReportsFixture } from "../../test/fixtures";
import { categoryColor } from "../../ui/series";
import {
  asOfMonthName,
  categoryHref,
  changeDelta,
  kpiTiles,
  netLabel,
  paceRows,
  paceView,
  parseMonths,
  parseView,
  splitModel,
  weekdayModel,
} from "./analysis";

const d = reportsFixture(6);

describe("url state", () => {
  test("parseMonths and parseView", () => {
    expect(parseMonths("12")).toBe(12);
    expect(parseMonths("7")).toBe(6);
    expect(parseMonths(null)).toBe(6);
    expect(parseView("month")).toBe("month");
    expect(parseView("x")).toBe("category");
  });

  test("category href", () => {
    expect(categoryHref(5, d.trend)).toBe("/activity?categoryId=5&from=2026-06-01");
    expect(categoryHref(5, reportsFixture(12).trend)).toBe("/activity?categoryId=5&from=2025-12-01");
    expect(categoryHref(5, [])).toBe("/activity?categoryId=5");
  });
});

describe("kpiTiles", () => {
  test("kpi tiles carry no captions", () => {
    expect(kpiTiles(d)).toEqual([
      { label: "Spent", value: "$8,243" },
      { label: "Avg per month", value: "$1,371.80" },
      { label: "Savings rate", value: "67%", tone: undefined },
      { label: "Net", value: "$16,957", tone: undefined },
    ]);
  });

  test("kpi tiles on a young history and when overspent", () => {
    expect(kpiTiles(youngReportsFixture())[1]).toEqual({ label: "Avg per month", value: "—" });
    const over = kpiTiles({
      ...d,
      summary: { ...d.summary, incomeMinor: 100000, spentMinor: 130000, netMinor: -30000, savingsRatePct: -30 },
    });
    expect(over[2]).toMatchObject({ value: "−30%", tone: "over" });
    expect(over[3]).toMatchObject({ value: "−$300", tone: "over" });
  });
});

describe("pace", () => {
  test("pace view", () => {
    const v = paceView(d.pace);
    expect(v.hint).toBe("Day 21 of 30 \u00b7 9 days left");
    expect(v.label).toBe("Projected month-end");
    expect(v.bigMinor).toBe(171000);
    expect(v.sub).toBe("$1,384.00 spent so far");
    expect(v.empty).toBe(false);
    expect(v.notes).toEqual([
      { text: "$110.00 over budget", tone: "bad" },
      { text: "$335.00 over your usual", tone: "bad" },
    ]);
  });

  test("pace view: flat, last day, young and empty", () => {
    const flat = paceView({ ...d.pace, projectedMinor: d.pace.spentMinor });
    expect(flat.label).toBe("Month-end so far");
    expect(flat.sub).toBe("no further spending projected yet");
    const last = paceView({ ...d.pace, dayOfMonth: 30 });
    expect(last.hint).toBe("Day 30 of 30");
    expect(last.label).toBe("Month-end");
    const young = paceView(youngReportsFixture().pace);
    expect(young.notes.map((n) => n.text)).toEqual(["$110.00 over budget"]);
    expect(paceView(emptyReportsFixture().pace).empty).toBe(true);
    expect(paceView({ ...d.pace, dayOfMonth: 29 }).hint).toBe("Day 29 of 30 \u00b7 1 day left");
    expect(paceView({ ...d.pace, budgetedMinor: 200000 }).notes[0]).toEqual({ text: "$290.00 under budget", tone: "ok" });
  });

  test("pace rows", () => {
    const rows = paceRows(d.pace);
    expect(rows).toHaveLength(4);
    expect(rows[0]).toMatchObject({
      name: "Groceries",
      color: categoryColor(d.pace.categories[0].categoryId, d.pace.categories[0].colorHex),
      spentText: "$412.00",
      budgetText: "/ $600.00",
      capPct: 100,
    });
    
    expect(rows[3].flag).toEqual({ text: "At limit", tone: "warn" });
    expect(rows.filter((r) => r.flag === null).length).toBeGreaterThan(0);
  });
});

describe("changeDelta", () => {
  test("shown only with a baseline and a non-zero change", () => {
    const by = (name: string) => d.categories.find((c) => c.name === name)!;
    expect(changeDelta(by("Groceries"), true)).toEqual({
      text: "▲ 9%",
      plainText: "up 9% vs avg",
      tone: "flat",
      title: "Last month $437.00 vs your average $400.00",
    });
    expect(changeDelta(by("Dining"), true)).toMatchObject({ text: "▲ 20%", tone: "up" });
    expect(changeDelta(by("Transport"), true)).toMatchObject({ text: "▼ 20%", tone: "down" });
    expect(changeDelta(by("Utilities"), true)).toBeNull();
    expect(changeDelta({ ...by("Dining"), changePct: 0 }, true)).toBeNull();
    expect(changeDelta(by("Dining"), false)).toBeNull();
  });
});

describe("split and colours", () => {
  test("split model for November", () => {
    const s = splitModel(d.categories);
    expect(s.totalMinor).toBe(138400);
    expect(s.segments.map((x) => [x.name, x.valueMinor, x.pct])).toEqual([
      ["Groceries", 41200, 30],
      ["Dining", 29000, 21],
      ["Transport", 17500, 13],
      ["Clothing", 15200, 11],
      ["Utilities", 14000, 10],
      ["Other", 21500, 16],
    ]);
    const byName = (n: string) => d.categories.find((c) => c.name === n)!;
    expect(s.segments[0].color).toBe(categoryColor(byName("Groceries").categoryId, byName("Groceries").colorHex));
    expect(s.segments[5].color).toBe("var(--series-other)");
  });

  test("split model on an empty window has no segments", () => {
    expect(splitModel(emptyReportsFixture().categories)).toEqual({ totalMinor: 0, segments: [] });
  });
});

describe("weekday, net, as-of", () => {
  test("weekday model", () => {
    const w = weekdayModel(d.weekdayAvgMinor);
    expect(w.empty).toBe(false);
    expect(w.bars[0].short).toBe("Mon");
    expect(w.bars.filter((b) => b.top).map((b) => b.short)).toEqual(["Sat"]);
    const z = weekdayModel([0, 0, 0, 0, 0, 0, 0]);
    expect(z.empty).toBe(true);
    expect(z.bars.every((b) => Number.isFinite(b.heightPct))).toBe(true);
  });

  test("netLabel and asOfMonthName", () => {
    expect(netLabel(420000, 138400)).toBe("+$2.8k");
    expect(netLabel(0, 30000)).toBe("\u2212$300");
    expect(asOfMonthName("2026-11-21")).toBe("November");
  });
});
