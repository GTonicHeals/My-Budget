import type { CategorySpend } from "../../api/types";

export interface StackSeries {
  /** categoryId as a string, or "other" for the rolled-up remainder. */
  key: string;
  name: string;
  /** Minor units, one per month. */
  values: number[];
}

/** Top `top` categories by total (ties by name), the rest summed per month into "Other". */
export function stackCategories(categories: CategorySpend[], top = 5): StackSeries[] {
  const sorted = [...categories].sort((a, b) => b.totalMinor - a.totalMinor || a.name.localeCompare(b.name));
  const series: StackSeries[] = sorted.slice(0, top).map((c) => ({
    key: String(c.categoryId),
    name: c.name,
    values: [...c.monthlyMinor],
  }));
  const rest = sorted.slice(top);
  if (rest.length > 0) {
    const len = Math.max(...rest.map((c) => c.monthlyMinor.length));
    const values = Array.from({ length: len }, (_, i) => rest.reduce((s, c) => s + (c.monthlyMinor[i] ?? 0), 0));
    series.push({ key: "other", name: "Other", values });
  }
  return series;
}
