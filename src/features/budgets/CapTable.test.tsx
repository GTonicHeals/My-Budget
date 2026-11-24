import { render, screen, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { describe, expect, it, vi } from "vitest";
import type { BudgetReportRow } from "../../api/types";
import { budgetReportFixture } from "../../test/fixtures";
import { CapTable } from "./CapTable";
import type { CapDraft } from "./plan";

function setup(over: { rows?: BudgetReportRow[]; all?: BudgetReportRow[]; drafts?: Record<number, CapDraft> } = {}) {
  const all = over.all ?? budgetReportFixture().rows;
  const onOpen = vi.fn();
  render(<CapTable rows={over.rows ?? all} allRows={all} drafts={over.drafts ?? {}} onOpen={onOpen} />);
  return { onOpen };
}

/** A row's item (its button plus the progress area under it). */
const rowOf = (name: string) => {
  const btn = screen.getByRole("button", { name: new RegExp(`^${name}`) });
  return { btn, item: within(btn.parentElement!) };
};

describe("CapTable", () => {
  it("rows: remaining trailing, '$spent of $budget' secondary and a progress bar", () => {
    setup();
    const g = rowOf("Groceries");
    expect(g.item.getByText("$188 left")).toBeInTheDocument();
    expect(g.item.getByText("$412 of $600")).toBeInTheDocument();
    expect(g.item.getByRole("progressbar", { name: "Groceries spent" })).toHaveAttribute("aria-valuenow", "69");
  });

  it("tone class only on warn and over", () => {
    setup();
    expect(rowOf("Groceries").item.getByText("$188 left").className).not.toMatch(/warn|over/);
    expect(rowOf("Transport").item.getByText("$10 left").className).toMatch(/warn/);
    expect(rowOf("Dining").item.getByText("$100 over").className).toMatch(/over/);
  });

  it("no budget: a dash, the spend as secondary, no bar", () => {
    setup();
    const c = rowOf("Clothing");
    expect(c.item.getByText("—")).toBeInTheDocument();
    expect(c.item.getByText("$45 spent")).toBeInTheDocument();
    expect(c.item.queryByRole("progressbar")).toBeNull();
    expect(rowOf("Gifts").item.getByText("No budget")).toBeInTheDocument();
  });

  it("rolled over is secondary text; weekly line reads 'This week $90 left' without its basis", () => {
    setup();
    expect(rowOf("Dining").item.getByText("$300 of $200 · −$50 rolled over")).toBeInTheDocument();
    const g = rowOf("Groceries");
    expect(g.item.getByText("This week $90 left")).toBeInTheDocument();
    expect(g.item.queryByText(/from \$214/)).toBeNull();
    expect(g.item.queryByText(/pace/)).toBeNull();
  });

  it("rows have no inputs, switches, legend or explanatory copy", () => {
    setup();
    expect(document.querySelector("input")).toBeNull();
    expect(screen.queryByRole("switch")).toBeNull();
    expect(document.querySelector('[aria-label="Legend"]')).toBeNull();
    expect(document.body.textContent).not.toMatch(/Pin = |Carry = |Changes save automatically/);
  });

  it("clicking a row calls onOpen with its id", async () => {
    const { onOpen } = setup();
    await userEvent.click(rowOf("Dining").btn);
    expect(onOpen).toHaveBeenCalledWith(5);
  });

  it("rows follow drafts", () => {
    setup({ drafts: { 3: { limit: "700", carry: false } } });
    expect(rowOf("Groceries").item.getByText("$412 of $700")).toBeInTheDocument();
  });

  it("total uses all rows even when filtered", () => {
    const rows = budgetReportFixture().rows.filter((r) => r.categoryId === 3);
    setup({ rows });
    const foot = within(screen.getByTestId("cap-total"));
    expect(foot.getByText("Total")).toBeInTheDocument();
    expect(foot.getByText("$847 of $900")).toBeInTheDocument();
  });

  it("no total line when nothing is budgeted", () => {
    const all = budgetReportFixture().rows.map((r) => ({
      ...r,
      limitMinor: null,
      templateLimitMinor: null,
      carryOverMinor: 0,
      carryOverEnabled: false,
      defaultBudgetMinor: 0,
    }));
    setup({ all });
    expect(screen.queryByTestId("cap-total")).not.toBeInTheDocument();
  });
});
