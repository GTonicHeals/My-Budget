import type { Category, CategoryKind } from "../../api/types";
import type { SortColumn, SortDir, TxnQuery } from "../../api/queries";
import { formatShortDate, isoDate, monthBounds } from "../../ui/dates";

export type RangePreset = "30" | "90" | "year" | "all";
export const PAGE_SIZE = 25;

export interface TxnFilters {
  search: string;
  kind: CategoryKind | null;
  categoryId: number | null;
  range: RangePreset | null;
  from: string;
  to: string;
  sort: SortColumn;
  dir: SortDir;
  page: number;
}

const ISO_DATE = /^\d{4}-\d{2}-\d{2}$/;
const RANGES: readonly string[] = ["30", "90", "year", "all"];
const SORTS: readonly string[] = ["Date", "Description", "Amount"];

export function defaultDir(col: SortColumn): SortDir {
  return col === "Description" ? "asc" : "desc";
}

export function parseFilters(p: URLSearchParams): TxnFilters {
  const kindRaw = p.get("kind");
  const kind = kindRaw === "Income" || kindRaw === "Expense" ? kindRaw : null;
  const catRaw = p.get("categoryId") ?? "";
  const categoryId = /^\d+$/.test(catRaw) && Number(catRaw) > 0 ? Number(catRaw) : null;
  const rangeRaw = p.get("range") ?? "";
  const range = RANGES.includes(rangeRaw) ? (rangeRaw as RangePreset) : null;
  const fromRaw = p.get("from") ?? "";
  const toRaw = p.get("to") ?? "";
  const sortRaw = p.get("sort") ?? "";
  const sort = SORTS.includes(sortRaw) ? (sortRaw as SortColumn) : "Date";
  const dirRaw = p.get("dir");
  const dir = dirRaw === "asc" || dirRaw === "desc" ? dirRaw : defaultDir(sort);
  const pageRaw = p.get("page") ?? "";
  const page = /^\d+$/.test(pageRaw) ? Number(pageRaw) : 0;
  return {
    search: p.get("search") ?? "",
    kind,
    categoryId,
    range,
    from: ISO_DATE.test(fromRaw) ? fromRaw : "",
    to: ISO_DATE.test(toRaw) ? toRaw : "",
    sort,
    dir,
    page,
  };
}

export function writeFilters(p: URLSearchParams, patch: Partial<TxnFilters>): URLSearchParams {
  const f: TxnFilters = { ...parseFilters(p), ...patch };
  if (!("page" in patch)) f.page = 0;
  const out = new URLSearchParams(p);
  const set = (key: string, value: string | null) => {
    if (value) out.set(key, value);
    else out.delete(key);
  };
  set("search", f.search);
  set("kind", f.kind);
  set("categoryId", f.categoryId !== null ? String(f.categoryId) : null);
  set("range", f.range);
  set("from", f.from);
  set("to", f.to);
  set("sort", f.sort !== "Date" ? f.sort : null);
  set("dir", f.dir !== defaultDir(f.sort) ? f.dir : null);
  set("page", f.page > 0 ? String(f.page) : null);
  return out;
}

export function nextSort(f: TxnFilters, col: SortColumn): { sort: SortColumn; dir: SortDir } {
  if (f.sort === col) return { sort: col, dir: f.dir === "asc" ? "desc" : "asc" };
  return { sort: col, dir: defaultDir(col) };
}

export const hasExplicitRange = (f: TxnFilters): boolean => !!(f.from || f.to || f.range);
export const searchesAllTime = (f: TxnFilters): boolean => !!f.search && !hasExplicitRange(f);
export const followsMonth = (f: TxnFilters): boolean => !hasExplicitRange(f) && !f.search;
export const hasContentFilters = (f: TxnFilters): boolean => !!(f.search || f.kind || f.categoryId);

export function effectiveRange(
  f: TxnFilters,
  year: number,
  month: number,
  today: Date,
): { from: string; to: string } {
  if (f.from || f.to) return { from: f.from, to: f.to };
  if (f.range === "all" || searchesAllTime(f)) return { from: "", to: "" };
  if (f.range === "year") return { from: `${today.getFullYear()}-01-01`, to: isoDate(today) };
  if (f.range === "30" || f.range === "90") {
    const d = new Date(today);
    d.setDate(d.getDate() - (Number(f.range) - 1));
    return { from: isoDate(d), to: isoDate(today) };
  }
  return monthBounds(year, month);
}

export const RANGE_LABEL: Record<RangePreset, string> = {
  "30": "Last 30 days",
  "90": "Last 90 days",
  year: "This year",
  all: "All time",
};

export function dateButtonLabel(f: TxnFilters, monthLabel: string): string {
  if (followsMonth(f)) return monthLabel;
  if (searchesAllTime(f)) return "All time (search)";
  if (f.range) return RANGE_LABEL[f.range];
  return "Custom range";
}

export function activePreset(f: TxnFilters): "month" | RangePreset | null {
  if (followsMonth(f)) return "month";
  if (searchesAllTime(f)) return "all";
  return f.range;
}

export interface FilterChip {
  key: "search" | "kind" | "categoryId" | "date";
  label: string;
}

export function filterChips(f: TxnFilters, categories: Category[]): FilterChip[] {
  const chips: FilterChip[] = [];
  if (f.search) chips.push({ key: "search", label: `“${f.search}”` });
  if (f.kind) chips.push({ key: "kind", label: f.kind });
  if (f.categoryId !== null) {
    chips.push({ key: "categoryId", label: categories.find((c) => c.id === f.categoryId)?.name ?? "Category" });
  }
  if (f.range) {
    chips.push({ key: "date", label: RANGE_LABEL[f.range] });
  } else if (f.from && f.to) {
    chips.push({ key: "date", label: `${formatShortDate(f.from)} – ${formatShortDate(f.to)}` });
  } else if (f.from) {
    chips.push({ key: "date", label: `From ${formatShortDate(f.from)}` });
  } else if (f.to) {
    chips.push({ key: "date", label: `Until ${formatShortDate(f.to)}` });
  }
  return chips;
}

export type EmptyKind = "filtered" | "month" | "allTime" | "range";

export function emptyKind(f: TxnFilters): EmptyKind {
  if (hasContentFilters(f)) return "filtered";
  if (followsMonth(f)) return "month";
  if (f.range === "all") return "allTime";
  return "range";
}

export function toTxnQuery(f: TxnFilters, range: { from: string; to: string }, ownerId: string | null): TxnQuery {
  return {
    page: f.page,
    pageSize: PAGE_SIZE,
    sort: f.sort,
    dir: f.dir,
    search: f.search,
    categoryId: f.categoryId,
    kind: f.kind,
    dateFrom: range.from,
    dateTo: range.to,
    ownerId,
  };
}
