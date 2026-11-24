import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { screen, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { emptyReportsFixture, reportsFixture, youngReportsFixture } from "../../test/fixtures";
import { renderWithProviders } from "../../test/render";
import { categoryColor } from "../../ui/series";
import { Breakdown } from "./Breakdown";

const ROUTE = "/money/analyze?m=2026-11";

function activityRows() {
  return screen.getAllByRole("link").filter((l) => l.getAttribute("href")?.startsWith("/money/activity"));
}

describe("Breakdown", () => {
  beforeEach(() => {
    vi.useFakeTimers({ toFake: ["Date"] });
    vi.setSystemTime(new Date(2026, 10, 21));
  });
  afterEach(() => vi.useRealTimers());

  it("by category: split bar for November and one row per category, no hint", () => {
    renderWithProviders(<Breakdown data={reportsFixture(6)} view="category" onView={() => {}} />, { route: ROUTE });
    expect(screen.getByRole("heading", { level: 2, name: "Where it goes" })).toBeInTheDocument();
    expect(screen.getByText("November so far")).toBeInTheDocument();
    expect(screen.getByText("$1,384.00")).toBeInTheDocument();
    expect(screen.getByRole("img", { name: "November spending by category" })).toBeInTheDocument();
    expect(screen.queryByText(/change is last month/)).not.toBeInTheDocument();
    expect(activityRows()).toHaveLength(7);
  });

  it("category row: swatch, name, share, amount, one bar, delta, no sparkline", () => {
    renderWithProviders(<Breakdown data={reportsFixture(6)} view="category" onView={() => {}} />, { route: ROUTE });
    const row = screen.getByRole("link", { name: "Dining, $1,691.00, up 20% vs avg" });
    expect(within(row).getByText("Dining")).toBeInTheDocument();
    expect(within(row).getByText("$1,691.00")).toBeInTheDocument();
    expect(within(row).getByText(/21%/)).toBeInTheDocument();
    expect(row.textContent).not.toMatch(/Lifestyle/);
    expect(within(row).getByText("▲ 20%")).toHaveAttribute("title", "Last month $264.00 vs your average $220.00");
    expect(screen.getAllByRole("progressbar", { name: /share$/ })).toHaveLength(7);
    expect(screen.getByRole("progressbar", { name: "Dining share" })).toBeInTheDocument();
    expect(row.querySelector("svg")).toBeNull();
  });

  it("row swatch uses categoryColor, so it matches the stacked chart", () => {
    const d = reportsFixture(6);
    renderWithProviders(<Breakdown data={d} view="category" onView={() => {}} />, { route: ROUTE });
    const cat = d.categories.find((c) => c.name === "Dining")!;
    const probe = document.createElement("div");
    probe.style.background = categoryColor(cat.categoryId, cat.colorHex);
    const row = screen.getByRole("link", { name: /^Dining,/ });
    const swatch = row.querySelector<HTMLElement>("span[aria-hidden='true'][style]")!;
    expect(swatch.style.background).toBe(probe.style.background);
  });

  it("no delta for a category with unknown change", () => {
    renderWithProviders(<Breakdown data={reportsFixture(6)} view="category" onView={() => {}} />, { route: ROUTE });
    const row = screen.getByRole("link", { name: /^Utilities,/ });
    expect(row.textContent).not.toMatch(/[▲▼]/);
    expect(row).toHaveAccessibleName(/^Utilities, \$[\d,.]+$/);
  });

  it("rows link to Activity filtered to the category for the window", () => {
    renderWithProviders(<Breakdown data={reportsFixture(6)} view="category" onView={() => {}} />, { route: ROUTE });
    const row = screen.getByRole("link", { name: /^Groceries,/ });
    expect(row).toHaveAttribute("href", "/money/activity?categoryId=3&from=2026-06-01&m=2026-11");
  });

  it("young history shows no delta and no dash column", () => {
    renderWithProviders(<Breakdown data={youngReportsFixture()} view="category" onView={() => {}} />, {
      route: ROUTE,
    });
    const rows = activityRows();
    expect(rows.length).toBeGreaterThan(0);
    for (const r of rows) {
      expect(within(r).queryByText("—")).not.toBeInTheDocument();
      expect(r.textContent).not.toMatch(/[▲▼]/);
    }
  });

  it("by month shows stacked columns and the cashflow chart", () => {
    renderWithProviders(<Breakdown data={reportsFixture(6)} view="month" onView={() => {}} />, { route: ROUTE });
    expect(screen.getByRole("heading", { level: 3, name: "Spending by month" })).toBeInTheDocument();
    expect(screen.getByRole("img", { name: "Spending by month, stacked by category" })).toBeInTheDocument();
    expect(screen.getByRole("heading", { level: 3, name: "Cashflow trend" })).toBeInTheDocument();
    expect(screen.getByRole("img", { name: "Income versus spending by month" })).toBeInTheDocument();
    expect(screen.queryByText(/Money in vs/)).not.toBeInTheDocument();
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
    expect(screen.getByText("Not enough history yet")).toBeInTheDocument();
  });
});
