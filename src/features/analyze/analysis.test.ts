import { describe, expect, test } from "vitest";
import { emptyReportsFixture, reportsFixture, youngReportsFixture } from "../../test/fixtures";
import { seriesColorMap } from "../../ui/series";
import {
  asOfMonthName,
  categoryHref,
  changeChip,
  kpiTiles,
  netLabel,
  paceRows,
  paceView,
  parseMonths,
  parseView,
  splitModel,
  weekdayModel,
  windowLabel,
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

  test("window label and category href", () => {
    expect(windowLabel(d.trend)).toBe("Jun 2026 \u2013 Nov 2026");
    expect(windowLabel([])).toBe("");
    expect(categoryHref(5, d.trend)).toBe("/activity?categoryId=5&from=2026-06-01");
    expect(categoryHref(5, reportsFixture(12).trend)).toBe("/activity?categoryId=5&from=2025-12-01");
    expect(categoryHref(5, [])).toBe("/activity?categoryId=5");
  });
});

describe("kpiTiles", () => {
  test("kpi tiles", () => {
    expect(kpiTiles(d)).toEqual([
      { label: "Spent", value: "$8,243.00", meta: "last 6 months", tone: null },
      { label: "Avg / month", value: "$1,371.80", meta: "over 5 full months", tone: null },
      { label: "Savings rate", value: "67%", meta: "healthy", tone: "up" },
      { label: "Net kept", value: "$16,957.00", meta: "income \u2212 spending", tone: "up" },
    ]);
  });

  test("kpi tiles on a young history and when overspent", () => {
    const young = kpiTiles(youngReportsFixture());
    expect(young[1]).toMatchObject({ value: "\u2014", meta: "not enough history yet" });
    const over = kpiTiles({
      ...d,
      summary: { ...d.summary, incomeMinor: 100000, spentMinor: 130000, netMinor: -30000, savingsRatePct: -30 },
    });
    expect(over[2]).toMatchObject({ value: "−30%", meta: "spending > income", tone: "down" });
    expect(over[3]).toMatchObject({ value: "−$300.00", meta: "overspent", tone: "down" });
    const none = kpiTiles({ ...d, summary: { ...d.summary, incomeMinor: 0, spentMinor: 0, netMinor: 0, savingsRatePct: 0 } });
    expect(none[2].meta).toBe("no income logged");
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
    expect(v.usualPct).toBeCloseTo((137500 / 184680) * 100);
  });

  test("pace view: flat, last day, young and empty", () => {
    const flat = paceView({ ...d.pace, projectedMinor: d.pace.spentMinor });
    expect(flat.label).toBe("Month-end so far");
    expect(flat.sub).toBe("no further spending projected yet");
    const last = paceView({ ...d.pace, dayOfMonth: 30 });
    expect(last.hint).toBe("Day 30 of 30");
    expect(last.label).toBe("Month-end");
    const young = paceView(youngReportsFixture().pace);
    expect(young.usualPct).toBeNull();
    expect(young.notes.map((n) => n.text)).toEqual(["$110.00 over budget"]);
    expect(paceView(emptyReportsFixture().pace).empty).toBe(true);
    expect(paceView({ ...d.pace, dayOfMonth: 29 }).hint).toBe("Day 29 of 30 \u00b7 1 day left");
    expect(paceView({ ...d.pace, budgetedMinor: 200000 }).notes[0]).toEqual({ text: "$290.00 under budget", tone: "ok" });
  });

  test("pace rows", () => {
    const rows = paceRows(d.pace, seriesColorMap(d.categories));
    expect(rows).toHaveLength(4);
    expect(rows[0]).toMatchObject({
      name: "Groceries",
      color: seriesColorMap(d.categories).get(rows[0].categoryId),
      spentText: "$412.00",
      budgetText: "/ $600.00",
      capPct: 100,
    });
    expect(paceRows(d.pace, new Map())[0].color).toBe("var(--series-other)");
    expect(rows[3].status).toBe("AtLimit");
  });
});

describe("changeChip", () => {
  test("change chips", () => {
    const by = (name: string) => d.categories.find((c) => c.name === name)!;
    expect(changeChip(by("Groceries"), true)).toEqual({
      text: "\u25b2 9% vs avg",
      plainText: "up 9% vs avg",
      tone: "flat",
      title: "Last month $437.00 vs your average $400.00",
    });
    expect(changeChip(by("Dining"), true)).toMatchObject({ text: "\u25b2 20% vs avg", tone: "up" });
    expect(changeChip(by("Transport"), true)).toMatchObject({ text: "\u25bc 20% vs avg", tone: "down" });
    expect(changeChip(by("Utilities"), true)).toEqual({ text: "new", plainText: "new", tone: "none", title: null });
    const young = youngReportsFixture().categories[0];
    expect(changeChip(young, false)).toEqual({ text: "\u2014", plainText: "no change data", tone: "none", title: "Needs 3 months of history" });
  });
});

describe("split and colours", () => {
  test("split model for November", () => {
    const s = splitModel(d.categories);
    expect(s.totalMinor).toBe(138400);
    expect(s.segments.map((x) => [x.name, x.valueMinor, x.pct, x.color])).toEqual([
      ["Groceries", 41200, 30, "var(--series-1)"],
      ["Dining", 29000, 21, "var(--series-2)"],
      ["Transport", 17500, 13, "var(--series-3)"],
      ["Clothing", 15200, 11, "var(--series-4)"],
      ["Utilities", 14000, 10, "var(--series-5)"],
      ["Other", 21500, 16, "var(--series-other)"],
    ]);
  });

  test("split model on an empty window has no segments", () => {
    expect(splitModel(emptyReportsFixture().categories)).toEqual({ totalMinor: 0, segments: [] });
  });

  test("series colour map", () => {
    const m = seriesColorMap(d.categories);
    expect(m.get(3)).toBe("var(--series-1)");
    expect(m.get(11)).toBe("var(--series-other)");
  });
});

describe("weekday, net, as-of", () => {
  test("weekday model", () => {
    const w = weekdayModel(d.weekdayAvgMinor);
    expect(w.empty).toBe(false);
    expect(w.topFull).toBe("Saturdays");
    expect(w.topMinor).toBe(7400);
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
