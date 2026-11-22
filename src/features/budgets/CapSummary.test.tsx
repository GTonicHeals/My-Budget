import { render, screen } from "@testing-library/react";
import { describe, expect, test } from "vitest";
import { budgetReportFixture } from "../../test/fixtures";
import { monthTiming } from "../home/timing";
import { CapSummary } from "./CapSummary";
import { planSummary } from "./plan";

const timing = monthTiming(2026, 11, new Date(2026, 10, 21));

describe("CapSummary", () => {
  test("meter for November", () => {
    const s = planSummary(budgetReportFixture().rows, {});
    render(<CapSummary summary={s} timing={timing} month={11} />);
    expect(screen.getByText("Spent so far this month")).toBeInTheDocument();
    expect(screen.getByText("$847.00")).toBeInTheDocument();
    expect(screen.getByText("of $900.00 planned")).toBeInTheDocument();
    expect(screen.getByText("94%")).toBeInTheDocument();
    expect(screen.getByText("$53.00 left \u00b7 about $5.30/day")).toBeInTheDocument();
    expect(screen.getByText("1 category over")).toBeInTheDocument();
    const un = screen.getByText("1 unbudgeted");
    expect(un).toHaveAttribute("title", "$45.00 spent with no budget set");
    expect(screen.queryByText("On track")).not.toBeInTheDocument();
  });

  test("meter with no caps", () => {
    const rows = budgetReportFixture().rows.map((r) => ({ ...r, templateLimitMinor: null, limitMinor: null, carryOverEnabled: false, spentMinor: 0 }));
    render(<CapSummary summary={planSummary(rows, {})} timing={timing} month={11} />);
    expect(screen.getByText("no budget set yet")).toBeInTheDocument();
    expect(screen.queryByText(/%/)).not.toBeInTheDocument();
    expect(screen.queryByText("On track")).not.toBeInTheDocument();
  });

  test("shows On track when nothing is over or unbudgeted", () => {
    const rows = budgetReportFixture().rows.filter((r) => r.categoryId === 3);
    render(<CapSummary summary={planSummary(rows, {})} timing={timing} month={11} />);
    expect(screen.getByText("On track")).toBeInTheDocument();
    expect(screen.queryByText(/over$/)).not.toBeInTheDocument();
  });
});
