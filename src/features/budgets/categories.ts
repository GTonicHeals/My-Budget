import type { BudgetGroup, CategoryAdmin } from "../../api/types";

export const GROUP_ORDER: BudgetGroup[] = ["Essentials", "Lifestyle", "Goals"];

export const GROUP_SWATCH: Record<BudgetGroup, string> = {
  Essentials: "var(--series-1)",
  Lifestyle: "var(--series-2)",
  Goals: "var(--series-3)",
};

/** Same palette as `/app`, so colours chosen there are offered here. */
export const SWATCHES = [
  "#c2502c",
  "#3f7a52",
  "#b9842a",
  "#46a4e4",
  "#7a5ea8",
  "#c0497f",
  "#2f8f83",
  "#9a7b3f",
  "#a8392b",
  "#5b7553",
  "#cf6b3f",
  "#6c6456",
];

const HEX = /^#[0-9a-f]{6}$/i;

export function swatchesFor(current: string | null): string[] {
  return current && HEX.test(current) && !SWATCHES.includes(current) ? [current, ...SWATCHES] : SWATCHES;
}

export interface Board {
  groups: Array<{ group: BudgetGroup; all: CategoryAdmin[]; shown: CategoryAdmin[] }>;
  income: { all: CategoryAdmin[]; shown: CategoryAdmin[] };
  archived: CategoryAdmin[];
}

export function boardModel(cats: CategoryAdmin[], search: string): Board {
  const q = search.trim().toLowerCase();
  const match = (c: CategoryAdmin) => !q || c.name.toLowerCase().includes(q);
  const active = cats.filter((c) => !c.isArchived);
  const income = active.filter((c) => c.kind === "Income");
  return {
    groups: GROUP_ORDER.map((group) => {
      const all = active.filter((c) => c.kind === "Expense" && c.group === group);
      return { group, all, shown: all.filter(match) };
    }),
    income: { all: income, shown: income.filter(match) },
    archived: cats.filter((c) => c.isArchived),
  };
}
