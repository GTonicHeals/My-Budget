import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { screen, within } from "@testing-library/react";
import { emptyReportsFixture, reportsFixture, youngReportsFixture } from "../../test/fixtures";
import { renderWithProviders } from "../../test/render";
import { categoryColor } from "../../ui/series";
import { InsightsCard, KpiRow, PaceCard } from "./SummaryCards";

const ROUTE = "/money/analyze?m=2026-11";

describe("SummaryCards", () => {
  beforeEach(() => {
    vi.useFakeTimers({ toFake: ["Date"] });
    vi.setSystemTime(new Date(2026, 10, 21));
  });
  afterEach(() => vi.useRealTimers());

  it("KPI row shows four stats with no captions", () => {
    renderWithProviders(<KpiRow data={reportsFixture(6)} />, { route: ROUTE });
    const row = screen.getByRole("region", { name: "Totals" });
    for (const label of ["Spent", "Avg per month", "Savings rate", "Net"]) {
      expect(within(row).getByText(label)).toBeInTheDocument();
    }
    expect(within(row).getByText("$8,243")).toBeInTheDocument();
    expect(within(row).getByText("67%")).toBeInTheDocument();
    expect(row.querySelectorAll("span")).toHaveLength(8);
    expect(row.textContent).not.toMatch(/healthy|last 6 months|income|not enough history/i);
  });

  it("KPI row shows a lone dash when the average is unavailable", () => {
    renderWithProviders(<KpiRow data={youngReportsFixture()} />, { route: ROUTE });
    const row = screen.getByRole("region", { name: "Totals" });
    expect(within(row).getByText("—")).toBeInTheDocument();
  });

  it("pace card numbers and notes, no legend", () => {
    const d = reportsFixture(6);
    renderWithProviders(<PaceCard pace={d.pace} trend={d.trend} />, { route: ROUTE });
    expect(screen.getByRole("heading", { level: 2, name: "This month" })).toBeInTheDocument();
    expect(screen.getByText("Day 21 of 30 · 9 days left")).toBeInTheDocument();
    expect(screen.getByText("Projected")).toBeInTheDocument();
    expect(screen.queryByText(/spent so far|projected yet/)).not.toBeInTheDocument();
    expect(screen.getByText("$1,710")).toBeInTheDocument();
    expect(screen.getByText(/\$110\.00 over budget/)).toBeInTheDocument();
    expect(screen.getByText(/\$335\.00 over your usual/)).toBeInTheDocument();
    expect(screen.getByRole("img", { name: "Spent $1,384.00, projected $1,710.00" })).toBeInTheDocument();
    expect(screen.queryByText("Spent")).not.toBeInTheDocument();
    expect(screen.queryByText("Budget $1,600.00")).not.toBeInTheDocument();
    expect(screen.queryByText("Usual $1,375.00")).not.toBeInTheDocument();
  });

  it("under budget is plain text; only over is toned", () => {
    const d = reportsFixture(6);
    renderWithProviders(<PaceCard pace={{ ...d.pace, budgetedMinor: 200000 }} trend={d.trend} />, { route: ROUTE });
    expect(screen.getByText("$290.00 under budget").className).toBe("");
    expect(screen.getByText("$335.00 over your usual").className).toMatch(/bad/);
  });

  it("pace rows link to Activity for the window; only warn/over rows show a status", () => {
    const d = reportsFixture(6);
    renderWithProviders(<PaceCard pace={d.pace} trend={d.trend} />, { route: ROUTE });
    expect(screen.getByRole("link", { name: /Dining/ })).toHaveAttribute(
      "href",
      "/money/activity?categoryId=5&from=2026-06-01&m=2026-11",
    );
    expect(screen.queryByText("On track")).not.toBeInTheDocument();
    for (const t of ["Over", "At risk", "At limit"]) expect(screen.getByText(t)).toBeInTheDocument();
  });

  it("pace rows are coloured by categoryColor and only warn/over rows are toned", () => {
    const d = reportsFixture(6);
    renderWithProviders(<PaceCard pace={d.pace} trend={d.trend} />, { route: ROUTE });
    const cat = d.pace.categories.find((c) => c.name === "Groceries")!;
    const probe = document.createElement("div");
    probe.style.background = categoryColor(cat.categoryId, cat.colorHex);
    const row = screen.getByRole("link", { name: /Groceries/ });
    const colored = Array.from(row.querySelectorAll<HTMLElement>("[style]")).filter((e) => e.style.background);
    expect(colored.length).toBeGreaterThan(0);
    for (const e of colored) expect(e.style.background).toBe(probe.style.background);
    const trailing = (name: RegExp) => screen.getByRole("link", { name }).querySelector("[class*=trailing]")!;
    expect(trailing(/Groceries/).className).toMatch(/ink/);
    expect(trailing(/Dining/).className).toMatch(/over/);
    expect(trailing(/Dining/).className).not.toMatch(/ink/);
  });

  it("young pace shows no usual note", () => {
    const d = youngReportsFixture();
    renderWithProviders(<PaceCard pace={d.pace} trend={d.trend} />, { route: ROUTE });
    expect(screen.queryByText(/usual/i)).not.toBeInTheDocument();
  });

  it("empty pace and no-budget pace", () => {
    const e = emptyReportsFixture();
    const { unmount } = renderWithProviders(<PaceCard pace={e.pace} trend={e.trend} />, { route: ROUTE });
    expect(screen.getByText("No spending yet")).toBeInTheDocument();
    unmount();
    const d = reportsFixture(6);
    renderWithProviders(<PaceCard pace={{ ...d.pace, categories: [] }} trend={d.trend} />, { route: ROUTE });
    expect(screen.queryByText(/Set budgets/)).not.toBeInTheDocument();
    expect(screen.queryByRole("link")).not.toBeInTheDocument();
  });

  it("insights: category insight is a link, the other is not, no subtitle", () => {
    const d = reportsFixture(6);
    renderWithProviders(<InsightsCard insights={d.insights} trend={d.trend} />, { route: ROUTE });
    expect(screen.getByRole("link", { name: /Dining is running hot/ })).toHaveAttribute(
      "href",
      expect.stringContaining("categoryId=5"),
    );
    expect(screen.getByText("Strong savings rate").closest("a")).toBeNull();
    expect(screen.getByRole("img", { name: "Alert" })).toBeInTheDocument();
    expect(screen.getByRole("img", { name: "Good news" })).toBeInTheDocument();
    expect(screen.queryByText("What stands out in your spending")).not.toBeInTheDocument();
  });

  it("renders nothing when there are no insights", () => {
    renderWithProviders(<InsightsCard insights={[]} trend={[]} />, { route: ROUTE });
    expect(screen.queryByRole("heading")).not.toBeInTheDocument();
    expect(screen.queryByText("Insights")).not.toBeInTheDocument();
  });
});
