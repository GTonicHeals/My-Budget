import { render, screen } from "@testing-library/react";
import { describe, expect, test } from "vitest";
import { budgetReportFixture } from "../../test/fixtures";
import { monthTiming } from "../home/timing";
import { CapSummary } from "./CapSummary";
import { planSummary } from "./plan";

const timing = monthTiming(2026, 11, new Date(2026, 10, 21));

describe("CapSummary", () => {
  test("hero: spent of budget, a bar, left and per day; no percent figure, no 'On track'", () => {
    const s = planSummary(budgetReportFixture().rows, {});
    render(<CapSummary summary={s} timing={timing} />);
    const region = screen.getByRole("region", { name: "Month summary" });
    expect(screen.getByText("Spent")).toBeInTheDocument();
    expect(screen.getByTestId("cap-hero")).toHaveTextContent("$847 of $900");
    expect(screen.getByRole("progressbar", { name: "Spent of budget" })).toHaveAttribute("aria-valuenow", "94");
    expect(screen.getByText("$53 left · $5/day")).toBeInTheDocument();
    expect(screen.getByText("1 category over").className).toMatch(/over/);
    expect(screen.getByText("$45 unbudgeted")).toBeInTheDocument();
    expect(region.textContent).not.toMatch(/%/);
    expect(screen.queryByText("On track")).not.toBeInTheDocument();
  });

  test("no caps: no bar, no 'of', 'No budgets yet'", () => {
    const rows = budgetReportFixture().rows.map((r) => ({ ...r, templateLimitMinor: null, limitMinor: null, carryOverEnabled: false, spentMinor: 0 }));
    render(<CapSummary summary={planSummary(rows, {})} timing={timing} />);
    expect(screen.getByTestId("cap-hero")).toHaveTextContent(/^\$0$/);
    expect(screen.queryByRole("progressbar")).not.toBeInTheDocument();
    expect(screen.getByText("No budgets yet")).toBeInTheDocument();
  });

  test("nothing over or unbudgeted shows no status text", () => {
    const rows = budgetReportFixture().rows.filter((r) => r.categoryId === 3);
    render(<CapSummary summary={planSummary(rows, {})} timing={timing} />);
    expect(screen.getByText("$188 left · $19/day")).toBeInTheDocument();
    expect(screen.queryByText("On track")).not.toBeInTheDocument();
    expect(screen.queryByText(/over$/)).not.toBeInTheDocument();
    expect(screen.queryByText(/unbudgeted/)).not.toBeInTheDocument();
  });
});
