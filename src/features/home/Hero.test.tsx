import { render, screen } from "@testing-library/react";
import { describe, expect, it } from "vitest";
import { emptyMonthFixture, monthFixture } from "../../test/fixtures";
import { formatMoney } from "../../ui/format";
import { Hero } from "./Hero";
import { monthTiming } from "./timing";

const current = monthTiming(2026, 11, new Date(2026, 10, 21)); // 10 days left
const past = monthTiming(2026, 10, new Date(2026, 10, 21));
const noop = () => {};

describe("Hero", () => {
  it("shows left to spend, on track and per-day for the current month", () => {
    const m = monthFixture();
    const { container } = render(<Hero month={m} timing={current} monthName="November" readOnly={false} onSetUpBudgets={noop} />);
    expect(screen.getByText("Left to spend · November")).toBeInTheDocument();
    expect(screen.getByText(formatMoney(m.leftToSpendMinor))).toBeInTheDocument();
    expect(screen.getByText("On track")).toBeInTheDocument();
    const perDay = formatMoney(Math.floor(m.leftToSpendMinor / 10));
    expect(container.textContent).toContain(`about ${perDay}/day for the 10 days left`);
  });

  it("shows the absolute amount when over budget", () => {
    const m = { ...monthFixture(), leftToSpendMinor: -4500 };
    const { container } = render(<Hero month={m} timing={current} monthName="November" readOnly={false} onSetUpBudgets={noop} />);
    expect(screen.getByText("Over budget · November")).toBeInTheDocument();
    expect(screen.getByText("$45.00")).toBeInTheDocument();
    expect(screen.getByText("$45.00").className).toMatch(/over/);
    expect(container.textContent).toContain("10 days still to go");
  });

  it("offers setup when nothing is budgeted, hidden when read-only", () => {
    const { container, rerender } = render(
      <Hero month={emptyMonthFixture()} timing={current} monthName="November" readOnly={false} onSetUpBudgets={noop} />,
    );
    expect(container.textContent).toContain("No budgets for November yet");
    expect(screen.getByRole("button", { name: "Set up budgets" })).toBeInTheDocument();
    expect(container.textContent).not.toMatch(/NaN|Infinity|\$-/);
    rerender(<Hero month={emptyMonthFixture()} timing={current} monthName="November" readOnly onSetUpBudgets={noop} />);
    expect(screen.queryByRole("button", { name: "Set up budgets" })).not.toBeInTheDocument();
  });

  it("says the month is closed when past", () => {
    const { container } = render(<Hero month={monthFixture()} timing={past} monthName="October" readOnly={false} onSetUpBudgets={noop} />);
    expect(container.textContent).toContain("October is closed");
  });

  it("shows the unbudgeted note only when there is unbudgeted spend", () => {
    const m = monthFixture();
    const { container, rerender } = render(<Hero month={m} timing={current} monthName="November" readOnly={false} onSetUpBudgets={noop} />);
    expect(m.unbudgetedSpentMinor).toBeGreaterThan(0);
    expect(container.textContent).toContain("spent in categories without a budget");
    rerender(<Hero month={{ ...m, unbudgetedSpentMinor: 0 }} timing={current} monthName="November" readOnly={false} onSetUpBudgets={noop} />);
    expect(container.textContent).not.toContain("without a budget");
  });

  it("renders the four summary stats", () => {
    render(<Hero month={monthFixture()} timing={current} monthName="November" readOnly={false} onSetUpBudgets={noop} />);
    for (const l of ["Income", "Budgeted", "Spent", "Net"]) expect(screen.getByText(l)).toBeInTheDocument();
  });

  it("says the month has not started when in the future", () => {
    const future = monthTiming(2026, 12, new Date(2026, 10, 21));
    const { container } = render(<Hero month={monthFixture()} timing={future} monthName="December" readOnly={false} onSetUpBudgets={noop} />);
    expect(container.textContent).toContain("this month hasn't started");
  });
});
