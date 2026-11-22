import { fireEvent, render, screen } from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";
import { reportsFixture } from "../../test/fixtures";
import { CashflowChart } from "./CashflowChart";

function mockPhone(matches: boolean) {
  vi.spyOn(window, "matchMedia").mockImplementation(
    (query: string) =>
      ({
        matches,
        media: query,
        addEventListener: () => {},
        removeEventListener: () => {},
      }) as unknown as MediaQueryList,
  );
}

describe("CashflowChart", () => {
  afterEach(() => vi.restoreAllMocks());

  it("draws an income and a spending bar per month with labels", () => {
    const { container } = render(<CashflowChart trend={reportsFixture(6).trend} />);
    expect(container.querySelectorAll("[data-bar]").length).toBe(12);
    expect(screen.getByLabelText("Nov · income $4,200.00")).toBeInTheDocument();
    expect(screen.getByLabelText("Nov · spending $1,384.00")).toBeInTheDocument();
    expect(screen.getAllByText("+$2.8k").length).toBeGreaterThan(0);
    expect(screen.getByRole("img", { name: "Income versus spending by month" })).toBeInTheDocument();
    expect(screen.getAllByText("Income").length).toBe(2); // legend + table header
  });

  it("hover shows the tooltip", () => {
    render(<CashflowChart trend={reportsFixture(6).trend} />);
    fireEvent.mouseEnter(screen.getByLabelText("Nov · income $4,200.00"));
    expect(screen.getByRole("tooltip")).toHaveTextContent("Nov · income $4,200.00");
  });

  it("a month with no income has a zero-height income bar and a minus net label", () => {
    const { container } = render(
      <CashflowChart trend={[{ year: 2026, month: 10, label: "Oct", incomeMinor: 0, expenseMinor: 30000 }]} />,
    );
    expect(screen.getByText("−$300")).toBeInTheDocument();
    expect(screen.getByText("−$300.00")).toBeInTheDocument();
    const income = container.querySelector('[data-bar="income"]')!;
    const m = /^M[\d.]+,([\d.]+)H[\d.]+V([\d.]+)H[\d.]+Z$/.exec(income.getAttribute("d") ?? "");
    expect(m).not.toBeNull();
    expect(m![1]).toBe(m![2]);
    expect(container.innerHTML).not.toMatch(/NaN|Infinity/);
  });

  it("empty trend shows the empty copy", () => {
    const copy = "Not enough history yet — log a few months of income and spending, and your trend grows here.";
    const { unmount } = render(<CashflowChart trend={[]} />);
    expect(screen.getByText(copy)).toBeInTheDocument();
    unmount();
    render(
      <CashflowChart trend={[{ year: 2026, month: 10, label: "Oct", incomeMinor: 0, expenseMinor: 0 }]} />,
    );
    expect(screen.getByText(copy)).toBeInTheDocument();
  });

  it("hides net labels on phones with more than 6 months", () => {
    mockPhone(true);
    const { container, unmount } = render(<CashflowChart trend={reportsFixture(12).trend} />);
    expect(container.textContent).not.toMatch(/\+\$/);
    unmount();
    const six = render(<CashflowChart trend={reportsFixture(6).trend} />);
    expect(six.container.textContent).toMatch(/\+\$/);
  });
});
