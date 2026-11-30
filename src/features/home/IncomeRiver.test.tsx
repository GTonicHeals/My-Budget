import { fireEvent, render, screen } from "@testing-library/react";
import { describe, expect, it } from "vitest";
import { emptyMonthFixture, monthFixture } from "../../test/fixtures";
import { formatMoney } from "../../ui/format";
import { IncomeRiver } from "./IncomeRiver";

const money = (n: number) => formatMoney(n, { cents: "auto" });

describe("IncomeRiver", () => {
  it("renders the region with a button per non-empty stream and percentages", () => {
    render(<IncomeRiver month={monthFixture()} />);
    expect(screen.getByRole("region", { name: "Where your income flowed" })).toBeInTheDocument();
    expect(screen.getByRole("button", { name: /^Essentials/ })).toBeInTheDocument();
    expect(screen.getByRole("button", { name: /^Lifestyle/ })).toBeInTheDocument();
    expect(screen.getByRole("button", { name: /^Kept/ })).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: /^Goals/ })).toBeNull();
    for (const p of ["50%", "9%", "41%"]) expect(screen.getByText(p)).toBeInTheDocument();
  });

  it("shows no caption when nothing is selected", () => {
    render(<IncomeRiver month={monthFixture()} />);
    expect(screen.queryByText(/stayed with you/)).toBeNull();
    expect(screen.queryByText(/Tap a stream/)).toBeNull();
  });

  it("selects a group, lists its categories and clears on a second click", () => {
    const month = monthFixture();
    const dining = month.groups.flatMap((g) => g.categories).find((c) => c.name === "Dining")!;
    render(<IncomeRiver month={month} />);
    const btn = screen.getByRole("button", { name: /^Lifestyle/ });
    fireEvent.click(btn);
    expect(btn).toHaveAttribute("aria-pressed", "true");
    expect(screen.getByText("Dining")).toBeInTheDocument();
    expect(screen.getByText("over by " + money(dining.spentMinor - dining.budgetMinor))).toBeInTheDocument();
    expect(screen.getByText("Entertainment")).toBeInTheDocument();
    fireEvent.click(btn);
    expect(btn).toHaveAttribute("aria-pressed", "false");
    expect(screen.queryByText("Dining")).toBeNull();
  });

  it("shows Kept details", () => {
    render(<IncomeRiver month={monthFixture()} />);
    fireEvent.click(screen.getByRole("button", { name: /^Kept/ }));
    expect(screen.getByText("So far")).toBeInTheDocument();
    expect(screen.getAllByText(money(171600)).length).toBeGreaterThan(0);
    expect(screen.getByText("Upcoming income isn't counted yet.")).toBeInTheDocument();
  });

  it("handles a shortfall month", () => {
    const { container } = render(<IncomeRiver month={{ ...monthFixture(), incomeMinor: 100000 }} />);
    expect(screen.queryByRole("button", { name: /^Kept/ })).toBeNull();
    expect(container.textContent).not.toContain("%");
    expect(screen.getByText(/^You've spent .* more than you earned in November\.$/)).toBeInTheDocument();
  });

  it("says there's no income yet instead of a shortfall when income is zero", () => {
    render(<IncomeRiver month={{ ...monthFixture(), incomeMinor: 0 }} />);
    expect(screen.getByText("No income recorded for November yet.")).toBeInTheDocument();
    expect(screen.queryByText(/more than you earned/)).toBeNull();
  });

  it("drops a stale selection when the month changes", () => {
    const { rerender } = render(<IncomeRiver month={monthFixture()} />);
    fireEvent.click(screen.getByRole("button", { name: /^Kept/ }));
    expect(screen.getByText("So far")).toBeInTheDocument();
    rerender(<IncomeRiver month={{ ...monthFixture(), incomeMinor: 100000 }} />);
    expect(screen.getByText(/more than you earned in November/)).toBeInTheDocument();
    for (const b of screen.getAllByRole("button")) expect(b).toHaveAttribute("aria-pressed", "false");
    expect(screen.getByRole("button", { name: /^Essentials/ })).toHaveStyle({ opacity: "1" });
  });

  it("renders nothing without income or spending", () => {
    const { container } = render(<IncomeRiver month={emptyMonthFixture()} />);
    expect(container).toBeEmptyDOMElement();
  });
});
