import type { CategorySpend } from "../api/types";
import { stackCategories } from "../features/home/stack";

export const OTHER_COLOR = "var(--series-other)";

/** Colour for the series at `index` (top 5 cycle `--series-1..5`; the rolled-up "other" is neutral). */
export function seriesColor(index: number, key: string): string {
  return key === "other" ? OTHER_COLOR : `var(--series-${(index % 5) + 1})`;
}

/** categoryId -> colour: the top 5 by window total get series colours, everything else is "other". */
export function seriesColorMap(categories: CategorySpend[]): Map<number, string> {
  const map = new Map<number, string>(categories.map((c) => [c.categoryId, OTHER_COLOR]));
  stackCategories(categories)
    .slice(0, 5)
    .forEach((s, i) => {
      if (s.key !== "other") map.set(Number(s.key), seriesColor(i, s.key));
    });
  return map;
}
