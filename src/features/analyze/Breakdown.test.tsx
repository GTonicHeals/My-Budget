import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { screen, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { emptyReportsFixture, reportsFixture, youngReportsFixture } from "../../test/fixtures";
import { renderWithProviders } from "../../test/render";
import { Breakdown } from "./Breakdown";

const ROUTE = "/money/analyze?m=2026-11";

describe("Breakdown", () => {
  beforeEach(() => {
    vi.useFakeTimers({ toFake: ["Date"] });
    vi.setSystemTime(new Date(2026, 10, 21));
  });
  afterEach(() => vi.useRealTimers());

  it("by category: split bar for November and one row per category", () => {
    renderWithProviders(<Breakdown data={reportsFixture(6)} view="category" onView={() => {}} />, { route: ROUTE });
    expect(screen.getByRole("heading", { level: 2, name: "Where it goes" })).toBeInTheDocument();
    expect(screen.getByText("November so far")).toBeInTheDocument();
    expect(screen.getByText("$1,384.00")).toBeInTheDocument();
    expect(screen.getByRole("img", { name: "November spending by category" })).toBeInTheDocument();
    expect(screen.getByText("Last 6 months · change is last month vs your average")).toBeInTheDocument();
    const rows = screen.getAllByRole("link").filter((l) => l.getAttribute("href")?.startsWith("/money/activity"));
    expect(rows).toHaveLength(7);
  });

  it("category row content and chip", () => {
    renderWithProviders(<Breakdown data={reportsFixture(6)} view="category" onView={() => {}} />, { route: ROUTE });
    const row = screen.getByRole("link", { name: "Dining, $1,691.00, up 20% vs avg" });
    expect(within(row).getByText("Lifestyle · 21%")).toBeInTheDocument();
    expect(within(row).getByText("▲ 20% vs avg")).toHaveAttribute(
      "title",
      "Last month $264.00 vs your average $220.00",
    );
  });

  it("rows link to Activity filtered to the category for the window", () => {
    renderWithProviders(<Breakdown data={reportsFixture(6)} view="category" onView={() => {}} />, { route: ROUTE });
    const row = screen.getByRole("link", { name: /^Groceries,/ });
    expect(row).toHaveAttribute("href", "/money/activity?categoryId=3&from=2026-06-01&m=2026-11");
  });

  it("young history chips show the em dash", () => {
    renderWithProviders(<Breakdown data={youngReportsFixture()} view="category" onView={() => {}} />, {
      route: ROUTE,
    });
    const rows = screen.getAllByRole("link").filter((l) => l.getAttribute("href")?.startsWith("/money/activity"));
    expect(rows.length).toBeGreaterThan(0);
    for (const r of rows) expect(within(r).getByText("—")).toBeInTheDocument();
  });

  it("by month shows stacked columns and the cashflow chart", () => {
    renderWithProviders(<Breakdown data={reportsFixture(6)} view="month" onView={() => {}} />, { route: ROUTE });
    expect(screen.getByRole("heading", { level: 3, name: "Spending by month" })).toBeInTheDocument();
    expect(screen.getByRole("img", { name: "Spending by month, stacked by category" })).toBeInTheDocument();
    expect(screen.getByRole("heading", { level: 3, name: "Cashflow trend" })).toBeInTheDocument();
    expect(screen.getByRole("img", { name: "Income versus spending by month" })).toBeInTheDocument();
  });

  it("toggle calls onView", async () => {
    vi.useRealTimers();
    const onView = vi.fn();
    renderWithProviders(<Breakdown data={reportsFixture(6)} view="category" onView={onView} />, { route: ROUTE });
    const group = screen.getByRole("group", { name: "Breakdown" });
    expect(within(group).getByRole("button", { name: "By category" })).toHaveAttribute("aria-pressed", "true");
    await userEvent.click(within(group).getByRole("button", { name: "By month" }));
    expect(onView).toHaveBeenCalledWith("month");
  });

  it("empty window copy in both views", () => {
    const d = emptyReportsFixture();
    const { unmount } = renderWithProviders(<Breakdown data={d} view="category" onView={() => {}} />, {
      route: ROUTE,
    });
    expect(screen.getByText("No spending in this window yet.")).toBeInTheDocument();
    expect(screen.queryByText(/so far/)).not.toBeInTheDocument();
    unmount();
    renderWithProviders(<Breakdown data={d} view="month" onView={() => {}} />, { route: ROUTE });
    expect(screen.getByText("No spending in this window yet.")).toBeInTheDocument();
    expect(screen.getByText(/Not enough history yet/)).toBeInTheDocument();
  });
});
