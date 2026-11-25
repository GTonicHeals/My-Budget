import { render, screen } from "@testing-library/react";
import { describe, expect, it } from "vitest";
import { emptyMonthFixture, monthFixture } from "../../test/fixtures";
import { WARN_SHARE } from "../../api/budgetStatus";
import { formatMoney } from "../../ui/format";
import { Hero } from "./Hero";
import { monthTiming } from "./timing";

const current = monthTiming(2026, 11, new Date(2026, 10, 21)); // 10 days left
const past = monthTiming(2026, 10, new Date(2026, 10, 21));
const noop = () => {};
const hero = (m = monthFixture(), timing = current, readOnly = false) => (
  <Hero month={m} timing={timing} readOnly={readOnly} onSetUpBudgets={noop} />
);

describe("Hero", () => {
  it("shows the left-to-spend label (sentence case) and an auto-cents figure", () => {
    const m = { ...monthFixture(), leftToSpendMinor: 123400 };
    const { container } = render(hero(m));
    const label = screen.getByText("Left to spend");
    expect(label.className).not.toMatch(/upper/i);
    expect(screen.getByText("$1,234")).toBeInTheDocument();
    expect(container.textContent).not.toMatch(/Nicely done|On track/);
  });

  it("keeps cents when the figure has them", () => {
    render(hero({ ...monthFixture(), leftToSpendMinor: 123456 }));
    expect(screen.getByText("$1,234.56")).toBeInTheDocument();
  });

  it("shows a spent bar with a today pace marker instead of a 'spent of budget' sentence", () => {
    const m = { ...monthFixture(), budgetedMinor: 200000, spentMinor: 150000, leftToSpendMinor: 50000 };
    const { container } = render(hero(m));
    const bar = screen.getByRole("progressbar", { name: "Budget spent" });
    expect(bar).toHaveAttribute("aria-valuenow", "75");
    expect(bar.querySelector('[class*="marker"]')).not.toBeNull();
    expect(container.textContent).not.toMatch(/ of .* spent|\/day| · /);
  });

  it("captions the bar with the daily allowance and days left", () => {
    const m = { ...monthFixture(), budgetedMinor: 286700, spentMinor: 0, leftToSpendMinor: 286700 };
    render(hero(m));
    const perDay = formatMoney(Math.floor(286700 / 10), { cents: false });
    expect(screen.getByText(`${perDay} a day`)).toBeInTheDocument();
    expect(screen.getByText("10 days left")).toBeInTheDocument();
  });

  it("drops the daily allowance when nothing is left, keeps days left", () => {
    render(hero({ ...monthFixture(), leftToSpendMinor: -4500 }));
    expect(screen.queryByText(/a day$/)).toBeNull();
    expect(screen.getByText("10 days left")).toBeInTheDocument();
  });

  it("singular day on the last day of the month", () => {
    const last = monthTiming(2026, 11, new Date(2026, 10, 30));
    render(hero(monthFixture(), last));
    expect(screen.getByText("1 day left")).toBeInTheDocument();
  });

  it("has no pace marker or allowance outside the current month", () => {
    render(hero(monthFixture(), past));
    const bar = screen.getByRole("progressbar", { name: "Budget spent" });
    expect(bar.querySelector('[class*="marker"]')).toBeNull();
    expect(screen.queryByText(/a day$|days? left/)).toBeNull();
  });

  it("marks a future month not started", () => {
    const future = monthTiming(2026, 12, new Date(2026, 10, 21));
    const { container } = render(hero(monthFixture(), future));
    expect(container.textContent).toContain("Not started");
  });

  it("renders no status word when healthy", () => {
    const m = { ...monthFixture(), budgetedMinor: 100000, spentMinor: 20000, leftToSpendMinor: 80000 };
    render(hero(m));
    expect(screen.queryByText("Over budget")).toBeNull();
    expect(screen.queryByText("At risk")).toBeNull();
  });

  it("renders a warn status word near the limit", () => {
    const m = { ...monthFixture(), budgetedMinor: 100000, spentMinor: 95000, leftToSpendMinor: 5000 };
    render(hero(m));
    expect(screen.getByText("At risk").className).toMatch(/warn/);
  });

  it("warns at the same share as the budget rows (WARN_SHARE)", () => {
    const at = { ...monthFixture(), budgetedMinor: 100000, spentMinor: 100000 * WARN_SHARE, leftToSpendMinor: 100000 * (1 - WARN_SHARE) };
    const { unmount } = render(hero(at));
    expect(screen.getByText("At risk")).toBeInTheDocument();
    unmount();
    const below = { ...at, spentMinor: at.spentMinor - 100, leftToSpendMinor: at.leftToSpendMinor + 100 };
    render(hero(below));
    expect(screen.queryByText("At risk")).toBeNull();
  });

  it("renders an over status word and negative figure when over", () => {
    const m = { ...monthFixture(), leftToSpendMinor: -4500 };
    render(hero(m));
    expect(screen.getByText("Over budget").className).toMatch(/over/);
    expect(screen.getByText("-$45").className).toMatch(/over/);
  });

  it("offers setup when nothing is budgeted, hidden when read-only", () => {
    const { container, rerender } = render(hero(emptyMonthFixture()));
    expect(container.textContent).toContain("No budgets yet");
    expect(screen.getByRole("button", { name: "Set up budgets" })).toBeInTheDocument();
    expect(container.textContent).not.toMatch(/NaN|Infinity|\$-/);
    rerender(hero(emptyMonthFixture(), current, true));
    expect(screen.queryByRole("button", { name: "Set up budgets" })).not.toBeInTheDocument();
  });

  it("marks a past month closed", () => {
    const { container } = render(hero(monthFixture(), past));
    expect(container.textContent).toContain("closed");
  });

  it("shows the unbudgeted amount only when there is unbudgeted spend", () => {
    const m = monthFixture();
    const { container, rerender } = render(hero(m));
    expect(m.unbudgetedSpentMinor).toBeGreaterThan(0);
    expect(container.textContent).toContain("unbudgeted");
    rerender(hero({ ...m, unbudgetedSpentMinor: 0 }));
    expect(container.textContent).not.toContain("unbudgeted");
  });

  it("stat row has exactly the four stats and no caption text", () => {
    const { container } = render(hero());
    const totals = screen.getByLabelText("Month totals");
    for (const l of ["Income", "Budgeted", "Spent", "Net"]) expect(screen.getByText(l)).toBeInTheDocument();
    expect(totals.children).toHaveLength(4);
    expect(container.textContent).not.toMatch(/received this month|across|of budget|nothing in or out|scheduled/);
  });
});
