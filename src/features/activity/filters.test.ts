import { describe, expect, test } from "vitest";
import { categoriesFixture } from "../../test/fixtures";
import {
  activePreset,
  dateButtonLabel,
  defaultDir,
  effectiveRange,
  emptyKind,
  filterChips,
  nextSort,
  PAGE_SIZE,
  parseFilters,
  toTxnQuery,
  writeFilters,
  type TxnFilters,
} from "./filters";

const today = new Date(2026, 10, 21);
const base = (): TxnFilters => parseFilters(new URLSearchParams());
const f = (patch: Partial<TxnFilters>): TxnFilters => ({ ...base(), ...patch });

describe("parseFilters", () => {
  test("defaults: no params -> Date desc, page 0, follows month", () => {
    expect(base()).toEqual({
      search: "", kind: null, categoryId: null, range: null, from: "", to: "",
      sort: "Date", dir: "desc", page: 0,
    });
  });

  test("parse rejects junk", () => {
    const p = new URLSearchParams("kind=Food&categoryId=-1&from=11/03&sort=Name&page=x&range=7&dir=up");
    expect(parseFilters(p)).toEqual(base());
  });

  test("parses valid values", () => {
    const p = new URLSearchParams("search=milk&kind=Income&categoryId=3&range=90&from=2026-11-03&to=2026-11-20&sort=Description&page=2");
    expect(parseFilters(p)).toEqual({
      search: "milk", kind: "Income", categoryId: 3, range: "90", from: "2026-11-03", to: "2026-11-20",
      sort: "Description", dir: "asc", page: 2,
    });
  });
});

describe("writeFilters", () => {
  test("resets page unless patched, drops defaults, keeps m and owner", () => {
    const p = new URLSearchParams("m=2026-11&owner=u3&page=3&sort=Amount");
    expect(Object.fromEntries(writeFilters(p, { kind: "Income" }))).toEqual({
      m: "2026-11", owner: "u3", sort: "Amount", kind: "Income",
    });
  });

  test("keeps page when patched; does not mutate input", () => {
    const p = new URLSearchParams("m=2026-11");
    const out = writeFilters(p, { page: 2 });
    expect(out.get("page")).toBe("2");
    expect(p.has("page")).toBe(false);
  });

  test("clearing a value deletes the param", () => {
    const p = new URLSearchParams("search=a&categoryId=3&range=30");
    expect(writeFilters(p, { search: "", categoryId: null, range: null }).toString()).toBe("");
  });

  test("dir is written only when it differs from the sort default", () => {
    const p = writeFilters(new URLSearchParams(), { sort: "Description", dir: "desc" });
    expect(p.get("dir")).toBe("desc");
    expect(writeFilters(new URLSearchParams("dir=asc"), { sort: "Date", dir: "desc" }).has("dir")).toBe(false);
  });
});

describe("sorting", () => {
  test("defaultDir", () => {
    expect(defaultDir("Description")).toBe("asc");
    expect(defaultDir("Date")).toBe("desc");
    expect(defaultDir("Amount")).toBe("desc");
  });

  test("nextSort", () => {
    expect(nextSort(f({ sort: "Date", dir: "desc" }), "Date")).toEqual({ sort: "Date", dir: "asc" });
    expect(nextSort(f({ sort: "Date", dir: "desc" }), "Description")).toEqual({ sort: "Description", dir: "asc" });
    expect(nextSort(f({ sort: "Description", dir: "asc" }), "Amount")).toEqual({ sort: "Amount", dir: "desc" });
  });
});

describe("effectiveRange", () => {
  test("follows the month", () => {
    expect(effectiveRange(base(), 2026, 11, today)).toEqual({ from: "2026-11-01", to: "2026-11-30" });
  });
  test("search without explicit range is unbounded", () => {
    expect(effectiveRange(f({ search: "coffee" }), 2026, 11, today)).toEqual({ from: "", to: "" });
  });
  test("search with range=30 keeps the range", () => {
    expect(effectiveRange(f({ search: "coffee", range: "30" }), 2026, 11, today)).toEqual({ from: "2026-10-23", to: "2026-11-21" });
  });
  test("year, all, custom from only", () => {
    expect(effectiveRange(f({ range: "year" }), 2026, 11, today)).toEqual({ from: "2026-01-01", to: "2026-11-21" });
    expect(effectiveRange(f({ range: "all" }), 2026, 11, today)).toEqual({ from: "", to: "" });
    expect(effectiveRange(f({ from: "2026-11-03" }), 2026, 11, today)).toEqual({ from: "2026-11-03", to: "" });
  });
});

describe("labels", () => {
  test("dateButtonLabel / activePreset", () => {
    expect(dateButtonLabel(base(), "November 2026")).toBe("November 2026");
    expect(activePreset(base())).toBe("month");
    expect(dateButtonLabel(f({ search: "x" }), "November 2026")).toBe("All time (search)");
    expect(activePreset(f({ search: "x" }))).toBe("all");
    expect(dateButtonLabel(f({ range: "90" }), "November 2026")).toBe("Last 90 days");
    expect(activePreset(f({ range: "90" }))).toBe("90");
    expect(dateButtonLabel(f({ from: "2026-11-03" }), "November 2026")).toBe("Custom range");
    expect(activePreset(f({ from: "2026-11-03" }))).toBeNull();
  });
});

describe("filterChips", () => {
  const cats = categoriesFixture();
  test("labels and order", () => {
    const chips = filterChips(
      f({ search: "milk", kind: "Expense", categoryId: 3, from: "2026-11-03", to: "2026-11-20" }),
      cats,
    );
    expect(chips.map((c) => c.label)).toEqual(["“milk”", "Expense", "Groceries", "Nov 3 – Nov 20"]);
    expect(chips.map((c) => c.key)).toEqual(["search", "kind", "categoryId", "date"]);
  });
  test("unknown category, from-only, to-only, preset", () => {
    expect(filterChips(f({ categoryId: 99 }), cats)[0].label).toBe("Category");
    expect(filterChips(f({ from: "2026-11-03" }), cats)[0].label).toBe("From Nov 3");
    expect(filterChips(f({ to: "2026-11-20" }), cats)[0].label).toBe("Until Nov 20");
    expect(filterChips(f({ range: "year" }), cats)[0].label).toBe("This year");
    expect(filterChips(base(), cats)).toEqual([]);
  });
});

describe("emptyKind", () => {
  test("four cases", () => {
    expect(emptyKind(f({ kind: "Income" }))).toBe("filtered");
    expect(emptyKind(base())).toBe("month");
    expect(emptyKind(f({ range: "all" }))).toBe("allTime");
    expect(emptyKind(f({ range: "30" }))).toBe("range");
    expect(emptyKind(f({ from: "2026-11-03" }))).toBe("range");
  });
});

test("toTxnQuery maps filters and range", () => {
  expect(toTxnQuery(f({ search: "a", kind: "Income", categoryId: 3, page: 2, sort: "Amount", dir: "asc" }), { from: "2026-11-01", to: "2026-11-30" }, "u3")).toEqual({
    page: 2, pageSize: PAGE_SIZE, sort: "Amount", dir: "asc", search: "a", categoryId: 3, kind: "Income",
    dateFrom: "2026-11-01", dateTo: "2026-11-30", ownerId: "u3",
  });
});
