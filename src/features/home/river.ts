import type { BudgetMonth } from "../../api/types";

export type StreamKey = "Essentials" | "Lifestyle" | "Goals" | "Other" | "Kept";
export interface RiverStream {
  key: StreamKey;
  amountMinor: number;
  pct: number | null;
  color: string;
}
export interface RiverModel {
  incomeMinor: number;
  shortfallMinor: number;
  totalMinor: number;
  streams: RiverStream[];
  keptPct: number | null;
}

const COLORS: Record<StreamKey, string> = {
  Essentials: "var(--ink)",
  Lifestyle: "var(--cat-1)",
  Goals: "var(--cat-4)",
  Other: "var(--series-other)",
  Kept: "var(--pos)",
};

/** Integer percentages of `total` that sum to 100 (largest-remainder). */
function percentages(amounts: number[], total: number): number[] {
  const raw = amounts.map((a) => (a / total) * 100);
  const out = raw.map(Math.floor);
  let left = 100 - out.reduce((s, n) => s + n, 0);
  const order = raw.map((r, i) => ({ i, rem: r - Math.floor(r) })).sort((a, b) => b.rem - a.rem || a.i - b.i);
  for (const { i } of order) {
    if (left <= 0) break;
    out[i]++;
    left--;
  }
  return out;
}

export function riverModel(month: BudgetMonth): RiverModel | null {
  const income = month.incomeMinor;
  const spent = month.spentMinor;
  if (income === 0 && spent === 0) return null;

  const shortfallMinor = Math.max(0, spent - income);
  const raw: { key: StreamKey; amountMinor: number }[] = [];
  let grouped = 0;
  for (const key of ["Essentials", "Lifestyle", "Goals"] as const) {
    const amountMinor = month.groups.filter((g) => g.group === key).reduce((s, g) => s + g.spentMinor, 0);
    grouped += amountMinor;
    raw.push({ key, amountMinor });
  }
  raw.push({ key: "Other", amountMinor: spent - grouped });
  raw.push({ key: "Kept", amountMinor: income - spent });

  const kept = raw.filter((s) => s.amountMinor > 0);
  const showPct = shortfallMinor === 0 && income > 0;
  const pcts = showPct ? percentages(kept.map((s) => s.amountMinor), income) : null;
  const streams: RiverStream[] = kept.map((s, i) => ({
    key: s.key,
    amountMinor: s.amountMinor,
    pct: pcts ? pcts[i] : null,
    color: COLORS[s.key],
  }));

  return {
    incomeMinor: income,
    shortfallMinor,
    totalMinor: Math.max(income, spent),
    streams,
    keptPct: streams.find((s) => s.key === "Kept")?.pct ?? null,
  };
}

export interface StreamLayout {
  key: StreamKey;
  srcTop: number;
  srcBottom: number;
  nodeTop: number;
  nodeBottom: number;
  labelTop: number;
}
export interface RiverLayout {
  height: number;
  barTop: number;
  barHeight: number;
  shortfallHeight: number;
  streams: StreamLayout[];
}

export const RIVER = { barHeight: 200, gap: 20, labelHeight: 44, labelGap: 4, minNode: 2, srcX: 22, nodeX: 150, nodeW: 12 } as const;

export function layoutRiver(model: RiverModel): RiverLayout {
  const { barHeight, gap, labelHeight, labelGap, minNode } = RIVER;
  const scale = barHeight / model.totalMinor;
  const shortfallHeight = model.shortfallMinor * scale;

  const heights = model.streams.map((s) => s.amountMinor * scale);
  const nodeHeights = heights.map((h) => Math.max(minNode, h));
  const column = nodeHeights.reduce((s, h) => s + h, 0) + gap * Math.max(0, nodeHeights.length - 1);
  // The column is normally taller than the bar; when a large shortfall makes it shorter,
  // grow the canvas to the bar and centre the nodes so nothing is clipped.
  const height = Math.max(column, barHeight);
  const barTop = (height - barHeight) / 2;
  let nodeY = (height - column) / 2;
  // Streams always sum to the whole bar (total = max(income, spent)); the shortfall stripe
  // overlays the top of it rather than pushing the sources down past the bar.
  let srcY = barTop;

  const streams: StreamLayout[] = model.streams.map((s, i) => {
    const srcTop = srcY;
    srcY += heights[i];
    const nodeTop = nodeY;
    nodeY += nodeHeights[i] + gap;
    return {
      key: s.key,
      srcTop,
      srcBottom: srcY,
      nodeTop,
      nodeBottom: nodeTop + nodeHeights[i],
      labelTop: nodeTop + nodeHeights[i] / 2 - labelHeight / 2,
    };
  });

  const step = labelHeight + labelGap;
  for (let i = 1; i < streams.length; i++) {
    streams[i].labelTop = Math.max(streams[i].labelTop, streams[i - 1].labelTop + step);
  }
  const last = streams[streams.length - 1];
  if (last && last.labelTop > height - labelHeight) {
    last.labelTop = height - labelHeight;
    for (let i = streams.length - 2; i >= 0; i--) {
      streams[i].labelTop = Math.min(streams[i].labelTop, streams[i + 1].labelTop - step);
    }
  }

  return { height, barTop, barHeight, shortfallHeight, streams };
}

export function ribbonPath(s: StreamLayout): string {
  const { srcX, nodeX } = RIVER;
  const mid = (srcX + nodeX) / 2;
  return `M${srcX},${s.srcTop} C${mid},${s.srcTop} ${mid},${s.nodeTop} ${nodeX},${s.nodeTop} L${nodeX},${s.nodeBottom} C${mid},${s.nodeBottom} ${mid},${s.srcBottom} ${srcX},${s.srcBottom} Z`;
}
