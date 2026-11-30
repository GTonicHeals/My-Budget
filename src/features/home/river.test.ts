import { describe, expect, it } from "vitest";
import { monthFixture } from "../../test/fixtures";
import { RIVER, layoutRiver, ribbonPath, riverModel } from "./river";

describe("riverModel", () => {
  it("splits the fixture into Essentials, Lifestyle and Kept", () => {
    const m = riverModel(monthFixture())!;
    expect(m.streams.map((s) => s.key)).toEqual(["Essentials", "Lifestyle", "Kept"]);
    expect(m.streams.map((s) => s.amountMinor)).toEqual([208700, 39700, 171600]);
    expect(m.streams.map((s) => s.pct)).toEqual([50, 9, 41]);
    expect(m.shortfallMinor).toBe(0);
    expect(m.totalMinor).toBe(420000);
    expect(m.keptPct).toBe(41);
  });

  it("uses CSS var colours", () => {
    const m = riverModel(monthFixture())!;
    expect(m.streams.map((s) => s.color)).toEqual(["var(--ink)", "var(--cat-1)", "var(--pos)"]);
  });

  it("adds Other for spending outside the groups, before Kept", () => {
    const f = monthFixture();
    const m = riverModel({ ...f, spentMinor: f.spentMinor + 5000, netMinor: f.netMinor - 5000 })!;
    expect(m.streams.map((s) => s.key)).toEqual(["Essentials", "Lifestyle", "Other", "Kept"]);
    expect(m.streams.find((s) => s.key === "Other")!.amountMinor).toBe(5000);
    expect(m.streams.find((s) => s.key === "Kept")!.amountMinor).toBe(166600);
    expect(m.streams.reduce((s, x) => s + (x.pct ?? 0), 0)).toBe(100);
  });

  it("reports a shortfall with no Kept and no percentages", () => {
    const m = riverModel({ ...monthFixture(), incomeMinor: 100000 })!;
    expect(m.streams.some((s) => s.key === "Kept")).toBe(false);
    expect(m.shortfallMinor).toBe(148400);
    expect(m.totalMinor).toBe(248400);
    expect(m.keptPct).toBeNull();
    expect(m.streams.every((s) => s.pct === null)).toBe(true);
  });

  it("treats zero income with spending as all shortfall", () => {
    const f = monthFixture();
    const m = riverModel({ ...f, incomeMinor: 0 })!;
    expect(m.shortfallMinor).toBe(f.spentMinor);
    expect(m.streams.every((s) => s.pct === null)).toBe(true);
  });

  it("returns null when income and spending are both zero", () => {
    const f = monthFixture();
    expect(riverModel({ ...f, incomeMinor: 0, spentMinor: 0, groups: f.groups.map((g) => ({ ...g, spentMinor: 0 })) })).toBeNull();
  });
});

function checkLayout(l: ReturnType<typeof layoutRiver>) {
  for (let i = 1; i < l.streams.length; i++) {
    expect(l.streams[i].nodeTop - l.streams[i - 1].nodeBottom).toBeCloseTo(RIVER.gap, 5);
    expect(l.streams[i].labelTop - l.streams[i - 1].labelTop).toBeGreaterThanOrEqual(
      RIVER.labelHeight + RIVER.labelGap - 1e-9,
    );
  }
  const last = l.streams[l.streams.length - 1];
  expect(last.labelTop + RIVER.labelHeight).toBeLessThanOrEqual(l.height + 1e-9);
}

describe("layoutRiver", () => {
  it("lays out the fixture", () => {
    const l = layoutRiver(riverModel(monthFixture())!);
    const sum = l.streams.reduce((s, x) => s + (x.srcBottom - x.srcTop), 0);
    expect(sum).toBeCloseTo(l.barHeight - l.shortfallHeight, 5);
    expect(l.streams[0].srcTop).toBeCloseTo(l.barTop + l.shortfallHeight, 5);
    checkLayout(l);
  });

  it("draws the shortfall at the top of the bar and keeps streams inside it", () => {
    const l = layoutRiver(riverModel({ ...monthFixture(), incomeMinor: 100000 })!);
    expect(l.shortfallHeight).toBeCloseTo((148400 / 248400) * l.barHeight, 5);
    expect(l.streams[0].srcTop).toBeCloseTo(l.barTop, 5);
    expect(l.streams[l.streams.length - 1].srcBottom).toBeCloseTo(l.barTop + l.barHeight, 5);
    checkLayout(l);
  });

  it("keeps streams inside the bar when there is no income yet", () => {
    const l = layoutRiver(riverModel({ ...monthFixture(), incomeMinor: 0 })!);
    expect(l.shortfallHeight).toBeCloseTo(l.barHeight, 5);
    expect(l.streams[0].srcTop).toBeCloseTo(l.barTop, 5);
    expect(l.streams[l.streams.length - 1].srcBottom).toBeCloseTo(l.barTop + l.barHeight, 5);
    checkLayout(l);
  });

  it("keeps a tiny stream visible and labels spaced", () => {
    const f = monthFixture();
    const groups = f.groups.map((g) => (g.group === "Goals" ? { ...g, spentMinor: 500 } : g));
    const m = riverModel({ ...f, groups, spentMinor: f.spentMinor + 500 })!;
    const l = layoutRiver(m);
    const goals = l.streams.find((s) => s.key === "Goals")!;
    expect(goals.nodeBottom - goals.nodeTop).toBeGreaterThanOrEqual(RIVER.minNode);
    checkLayout(l);
  });
});

describe("ribbonPath", () => {
  it("builds the cubic ribbon", () => {
    const d = ribbonPath({ key: "Kept", srcTop: 10, srcBottom: 50, nodeTop: 20, nodeBottom: 60, labelTop: 0 });
    expect(d).toBe("M22,10 C86,10 86,20 150,20 L150,60 C86,60 86,50 22,50 Z");
  });
});
