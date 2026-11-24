import { readFileSync } from "node:fs";
import { render, screen, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { describe, expect, it, vi } from "vitest";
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
    onSort: vi.fn(),
    onPage: vi.fn(),
    onEdit: vi.fn(),
    onDelete: vi.fn(),
    onClearFilters: vi.fn(),
    onShowAllTime: vi.fn(),
  };
  render(<TxnList {...props} />);
  return props;
}

const cssText = readFileSync("src/features/activity/TxnList.module.css", "utf8");

describe("TxnList", () => {
  it("renders rows with signed amounts", () => {
    setup();
    expect(screen.getByText("−$41.20")).toBeInTheDocument();
    expect(screen.getByText("+$2,500.00")).toBeInTheDocument();
  });

  it("description fallbacks and merchant suffix", () => {
    setup();
    expect(screen.getByText("Weekly shop")).toBeInTheDocument();
    expect(screen.getByText("· FreshCo")).toBeInTheDocument();
    expect(screen.getByText("Cafe Luna")).toBeInTheDocument();
  });

  it("transfer tag and logged-by chip", () => {
    setup();
    expect(screen.getByText("Savings Transfer · transfer")).toBeInTheDocument();
    expect(screen.getByText("Added by Sam")).toBeInTheDocument();
  });

  it("chip reads 'Added by you' for the viewer's own joint rows", () => {
    setup({ page: txnPageFixture({ items: [txnRow({ id: 1, loggedBy: "You" })] }) });
    expect(screen.getByText("Added by you")).toBeInTheDocument();
  });

  it("edit and delete call back with the row", async () => {
    const user = userEvent.setup();
    const p = setup();
    await user.click(screen.getByRole("button", { name: "Edit Weekly shop" }));
    expect(p.onEdit).toHaveBeenCalledWith(p.page!.items[0]);
    await user.click(screen.getByRole("button", { name: "Delete Milk" }));
    expect(p.onDelete).toHaveBeenCalledWith(p.page!.items[4]);
  });

  it("view-only ledger shows no edit or delete buttons and the view-only note", () => {
    setup({ page: txnPageFixture({ canEdit: false }) });
    expect(screen.getByText("View-only ledger.")).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: /^Edit / })).toBeNull();
    expect(screen.queryByRole("button", { name: /^Delete / })).toBeNull();
  });

  it("sort header: active column shows its direction; clicking Amount calls onSort('Amount')", async () => {
    const user = userEvent.setup();
    const p = setup({ filters: { sort: "Date", dir: "desc" } });
    const date = screen.getByRole("button", { name: "Sort by Date" });
    expect(date).toHaveAttribute("aria-pressed", "true");
    expect(date.querySelector("svg.lucide-chevron-down")).not.toBeNull();
    const amount = screen.getByRole("button", { name: "Sort by Amount" });
    expect(amount).toHaveAttribute("aria-pressed", "false");
    expect(amount.querySelector("svg")).toBeNull();
    await user.click(amount);
    expect(p.onSort).toHaveBeenCalledWith("Amount");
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

  it("each empty state with its action", async () => {
    const user = userEvent.setup();
    const empty = txnPageFixture({ items: [], totalItems: 0 });
    const a = setup({ page: empty, filters: { search: "zzz" } });
    expect(screen.getByText("No transactions match these filters.")).toBeInTheDocument();
    await user.click(screen.getByRole("button", { name: "Clear filters" }));
    expect(a.onClearFilters).toHaveBeenCalled();
  });

  it("month empty state offers all time", async () => {
    const user = userEvent.setup();
    const p = setup({ page: txnPageFixture({ items: [], totalItems: 0 }) });
    expect(screen.getByText("No transactions in November 2026.")).toBeInTheDocument();
    await user.click(screen.getByRole("button", { name: "Show all time" }));
    expect(p.onShowAllTime).toHaveBeenCalled();
  });

  it("all-time and range empty states", () => {
    setup({ page: txnPageFixture({ items: [], totalItems: 0 }), filters: { range: "all" } });
    expect(screen.getByText("No transactions yet.")).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Show all time" })).toBeNull();
  });

  it("edit button is a real box with a visible focus ring", () => {
    expect(cssText).toMatch(/button\.editBtn:focus-visible[^{]*\{[^}]*outline:[^}]*var\(--ink\)/);
    expect(cssText).not.toMatch(/\.editBtn \{[^}]*display: contents/);
  });
});
