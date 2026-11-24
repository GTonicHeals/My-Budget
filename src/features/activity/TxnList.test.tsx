import { render, screen, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { categoriesFixture, txnPageFixture, txnRow } from "../../test/fixtures";
import type { TransactionPage } from "../../api/types";
import { parseFilters, type TxnFilters } from "./filters";
import { TxnList } from "./TxnList";

function setup(over: { page?: TransactionPage; filters?: Partial<TxnFilters>; loading?: boolean } = {}) {
  const props = {
    page: "page" in over ? over.page : txnPageFixture(),
    loading: over.loading ?? false,
    filters: { ...parseFilters(new URLSearchParams()), ...over.filters },
    categories: categoriesFixture(),
    monthLabel: "November 2026",
    onPage: vi.fn(),
    onEdit: vi.fn(),
    onClearFilters: vi.fn(),
    onShowAllTime: vi.fn(),
  };
  render(<TxnList {...props} />);
  return props;
}

beforeEach(() => {
  vi.useFakeTimers({ toFake: ["Date"] });
  vi.setSystemTime(new Date(2026, 10, 19));
});
afterEach(() => vi.useRealTimers());

describe("TxnList", () => {
  it("has no table header row", () => {
    setup();
    expect(screen.queryByRole("button", { name: /^Sort by/ })).toBeNull();
    expect(screen.queryByText("Category")).toBeNull();
  });

  it("groups rows under date headings (Yesterday, weekday date)", () => {
    setup();
    const headings = screen.getAllByRole("heading", { level: 2 }).map((h) => h.textContent);
    expect(headings).toEqual(["Yesterday", "Sun, Nov 15", "Thu, Nov 12", "Mon, Nov 9", "Tue, Nov 3"]);
  });

  it("rows sharing a date share one heading and keep their order", () => {
    setup({
      page: txnPageFixture({
        items: [
          txnRow({ id: 1, description: "First", date: "2026-11-18" }),
          txnRow({ id: 2, description: "Second", date: "2026-11-18" }),
          txnRow({ id: 3, description: "Third", date: "2026-11-17" }),
        ],
        totalItems: 3,
      }),
    });
    expect(screen.getAllByRole("heading", { level: 2 })).toHaveLength(2);
    const group = screen.getByRole("heading", { name: "Yesterday" }).closest("section")!;
    const names = within(group).getAllByRole("button").map((b) => b.getAttribute("aria-label"));
    expect(names).toEqual(["Edit First", "Edit Second"]);
  });

  it("renders signed amounts; income is positive-toned", () => {
    setup();
    expect(screen.getByText("−$41.20")).toBeInTheDocument();
    const income = screen.getByText("+$2,500.00");
    expect(income.className).toMatch(/pos/);
    expect(screen.getByText("−$41.20").className).not.toMatch(/pos/);
  });

  it("title is the description or merchant; category is the secondary line", () => {
    setup();
    expect(screen.getByText("Weekly shop")).toBeInTheDocument();
    expect(screen.getByText("Groceries · FreshCo")).toBeInTheDocument();
    expect(screen.getByText("Cafe Luna")).toBeInTheDocument();
    expect(screen.getByText("Dining")).toBeInTheDocument();
  });

  it("transfer tag and logged-by in the secondary line", () => {
    setup();
    expect(screen.getByText("Savings Transfer · transfer")).toBeInTheDocument();
    expect(screen.getByText("Groceries · Added by Sam")).toBeInTheDocument();
  });

  it("reads 'Added by you' for the viewer's own joint rows", () => {
    setup({ page: txnPageFixture({ items: [txnRow({ id: 1, loggedBy: "You" })] }) });
    expect(screen.getByText("Groceries · Added by you")).toBeInTheDocument();
  });

  it("tapping a row calls onEdit with it; there is no inline delete", async () => {
    const user = userEvent.setup();
    const p = setup();
    await user.click(screen.getByRole("button", { name: "Edit Weekly shop" }));
    expect(p.onEdit).toHaveBeenCalledWith(p.page!.items[0]);
    expect(screen.queryByRole("button", { name: /^Delete / })).toBeNull();
  });

  it("view-only ledger shows no edit buttons and the view-only note", () => {
    setup({ page: txnPageFixture({ canEdit: false }) });
    expect(screen.getByText("View-only ledger.")).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: /^Edit / })).toBeNull();
  });

  it("a non-date sort is a flat list with the date in the secondary line", () => {
    setup({ filters: { sort: "Amount", dir: "desc" } });
    expect(screen.queryAllByRole("heading", { level: 2 })).toHaveLength(0);
    expect(screen.getByText("Groceries · FreshCo · Nov 18")).toBeInTheDocument();
  });

  it("pager text and disabled ends", async () => {
    const user = userEvent.setup();
    const p = setup({ page: txnPageFixture({ totalItems: 60, page: 1 }) });
    expect(screen.getByText("26–50 of 60")).toBeInTheDocument();
    const next = screen.getByRole("button", { name: "Next" });
    expect(screen.getByRole("button", { name: "Previous" })).toBeEnabled();
    expect(next).toBeEnabled();
    await user.click(next);
    expect(p.onPage).toHaveBeenCalledWith(2);
  });

  it("pager disables Next on the last page", () => {
    setup({ page: txnPageFixture({ totalItems: 60, page: 2 }) });
    expect(screen.getByText("51–60 of 60")).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Next" })).toBeDisabled();
  });

  it("loading with no data shows skeleton rows", () => {
    setup({ page: undefined, loading: true });
    expect(screen.getByTestId("txn-skeleton")).toHaveAttribute("aria-busy", "true");
    expect(within(screen.getByTestId("txn-skeleton")).getAllByRole("presentation")).toHaveLength(6);
  });

  it("filtered empty state offers Clear filters", async () => {
    const user = userEvent.setup();
    const empty = txnPageFixture({ items: [], totalItems: 0 });
    const a = setup({ page: empty, filters: { search: "zzz" } });
    expect(screen.getByText("No transactions match")).toBeInTheDocument();
    await user.click(screen.getByRole("button", { name: "Clear filters" }));
    expect(a.onClearFilters).toHaveBeenCalled();
  });

  it("month empty state names the month and offers all time", async () => {
    const user = userEvent.setup();
    const p = setup({ page: txnPageFixture({ items: [], totalItems: 0 }) });
    expect(screen.getByText("No transactions in November")).toBeInTheDocument();
    await user.click(screen.getByRole("button", { name: "Show all time" }));
    expect(p.onShowAllTime).toHaveBeenCalled();
  });

  it("all-time empty state has no action", () => {
    setup({ page: txnPageFixture({ items: [], totalItems: 0 }), filters: { range: "all" } });
    expect(screen.getByText("No transactions yet")).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Show all time" })).toBeNull();
  });
});
