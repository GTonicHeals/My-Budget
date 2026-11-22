import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { screen, within } from "@testing-library/react";
import { emptyReportsFixture, reportsFixture, youngReportsFixture } from "../../test/fixtures";
import { renderWithProviders } from "../../test/render";
import { InsightsCard, KpiRow, PaceCard } from "./SummaryCards";

const ROUTE = "/money/analyze?m=2026-11";

describe("SummaryCards", () => {
  beforeEach(() => {
    vi.useFakeTimers({ toFake: ["Date"] });
    vi.setSystemTime(new Date(2026, 10, 21));
  });
  afterEach(() => vi.useRealTimers());

  it("KPI row shows the four tiles", () => {
    renderWithProviders(<KpiRow data={reportsFixture(6)} />, { route: ROUTE });
    const row = screen.getByRole("region", { name: "Totals" });
    expect(within(row).getByText("Spent")).toBeInTheDocument();
    expect(within(row).getByText("$8,243.00")).toBeInTheDocument();
    expect(within(row).getByText("last 6 months")).toBeInTheDocument();
    expect(within(row).getByText("Savings rate")).toBeInTheDocument();
    expect(within(row).getByText("67%")).toBeInTheDocument();
    expect(within(row).getByText("healthy")).toBeInTheDocument();
    expect(within(row).getAllByText(/./).length).toBeGreaterThan(8);
  });

  it("pace card numbers, notes and legend", () => {
    const d = reportsFixture(6);
    renderWithProviders(<PaceCard pace={d.pace} trend={d.trend} categories={d.categories} />, { route: ROUTE });
    expect(screen.getByRole("heading", { level: 2, name: "This month" })).toBeInTheDocument();
    expect(screen.getByText("Day 21 of 30 · 9 days left")).toBeInTheDocument();
    expect(screen.getByText("Projected month-end")).toBeInTheDocument();
    expect(screen.getByText("$1,710.00")).toBeInTheDocument();
    expect(screen.getByText(/\$110\.00 over budget/)).toBeInTheDocument();
    expect(screen.getByText(/\$335\.00 over your usual/)).toBeInTheDocument();
    expect(screen.getByText("Budget $1,600.00")).toBeInTheDocument();
    expect(screen.getByText("Usual $1,375.00")).toBeInTheDocument();
    expect(screen.getByRole("img", { name: "Spent $1,384.00, projected $1,710.00" })).toBeInTheDocument();
  });

  it("pace rows link to Activity for the window", () => {
    const d = reportsFixture(6);
    renderWithProviders(<PaceCard pace={d.pace} trend={d.trend} categories={d.categories} />, { route: ROUTE });
    expect(screen.getByRole("link", { name: /Dining/ })).toHaveAttribute(
      "href",
      "/money/activity?categoryId=5&from=2026-06-01&m=2026-11",
    );
    for (const t of ["On track", "Over", "At risk", "At limit"]) expect(screen.getByText(t)).toBeInTheDocument();
  });

  it("young pace shows no usual note or legend", () => {
    const d = youngReportsFixture();
    renderWithProviders(<PaceCard pace={d.pace} trend={d.trend} categories={d.categories} />, { route: ROUTE });
    expect(screen.queryByText(/usual/i)).not.toBeInTheDocument();
  });

  it("empty pace and no-budget pace copy", () => {
    const e = emptyReportsFixture();
    const { unmount } = renderWithProviders(<PaceCard pace={e.pace} trend={e.trend} categories={e.categories} />, { route: ROUTE });
    expect(screen.getByText("No spending yet this month.")).toBeInTheDocument();
    unmount();
    const d = reportsFixture(6);
    renderWithProviders(<PaceCard pace={{ ...d.pace, categories: [] }} trend={d.trend} categories={d.categories} />, { route: ROUTE });
    expect(screen.getByText("Set budgets to see each category’s pace here.")).toBeInTheDocument();
  });

  it("insights: category insight is a link, the other is not", () => {
    const d = reportsFixture(6);
    renderWithProviders(<InsightsCard insights={d.insights} trend={d.trend} />, { route: ROUTE });
    expect(screen.getByRole("link", { name: /Dining is running hot/ })).toHaveAttribute(
      "href",
      expect.stringContaining("categoryId=5"),
    );
    expect(screen.getByText("Strong savings rate").closest("a")).toBeNull();
    expect(screen.getByRole("img", { name: "Alert" })).toBeInTheDocument();
    expect(screen.getByRole("img", { name: "Good news" })).toBeInTheDocument();
  });

  it("no insights copy", () => {
    renderWithProviders(<InsightsCard insights={[]} trend={[]} />, { route: ROUTE });
    expect(screen.getByText("Nothing stands out right now — your spending looks steady.")).toBeInTheDocument();
  });
});
