import { render, screen, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { describe, expect, it, vi } from "vitest";
import type { BudgetReportRow } from "../../api/types";
import { budgetReportFixture } from "../../test/fixtures";
import { CapTable } from "./CapTable";
import { draftOf } from "./plan";

function setup(over: { rows?: BudgetReportRow[]; all?: BudgetReportRow[]; canEdit?: boolean; pinBusy?: boolean } = {}) {
  const all = over.all ?? budgetReportFixture().rows;
  const drafts = Object.fromEntries(all.map((r) => [r.categoryId, draftOf(r)]));
  const spies = { onDraft: vi.fn(), onCommit: vi.fn(), onCarry: vi.fn(), onPin: vi.fn() };
  render(
    <CapTable
      rows={over.rows ?? over.all ?? all}
      allRows={all}
      drafts={drafts}
      canEdit={over.canEdit ?? true}
      pinBusy={over.pinBusy ?? false}
      {...spies}
    />,
  );
  return spies;
}

const rowOf = (id: number) => {
  const el = document.querySelector<HTMLElement>(`[data-cap="${id}"]`);
  if (!el) throw new Error(`no row ${id}`);
  return within(el);
};

describe("CapTable", () => {
  it("renders each row with spent, remaining and status labels", () => {
    setup();
    const g = rowOf(3);
    expect(g.getByText("$412.00")).toBeInTheDocument();
    expect(g.getByText("$188.00")).toBeInTheDocument();
    expect(g.getByRole("img", { name: "On track: under 80% of the budget spent" })).toBeInTheDocument();
    const c = rowOf(6);
    expect(c.getByText("No budget")).toBeInTheDocument();
    expect(c.getByRole("img", { name: "No budget set for this month" })).toBeInTheDocument();
  });

  it("tags and weekly line", () => {
    setup();
    expect(rowOf(4).getByText("from default")).toBeInTheDocument();
    expect(rowOf(5).getByText("\u2212$50.00 rolled over")).toBeInTheDocument();
    const g = rowOf(3);
    expect(g.getByText(/This week:/)).toBeInTheDocument();
    expect(g.getByText("$90.00 left")).toBeInTheDocument();
    expect(g.getByText(/of \$150\.00/)).toBeInTheDocument();
    expect(g.getByText("from $214.29 left over 10 days")).toBeInTheDocument();
    expect(g.getByText("on pace")).toBeInTheDocument();
  });

  it("typing calls onDraft; blur and Enter call onCommit", async () => {
    const s = setup();
    const input = screen.getByLabelText("Dining budget");
    await userEvent.type(input, "5");
    expect(s.onDraft).toHaveBeenLastCalledWith(5, { limit: "2505", carry: true });
    await userEvent.tab();
    expect(s.onCommit).toHaveBeenCalledWith(5);
    s.onCommit.mockClear();
    await userEvent.type(screen.getByLabelText("Groceries budget"), "{Enter}");
    expect(s.onCommit).toHaveBeenCalledWith(3);
  });

  it("carry switch toggles and is disabled while the cap is 0", async () => {
    const s = setup();
    expect(rowOf(6).getByRole("switch")).toBeDisabled();
    await userEvent.click(rowOf(3).getByRole("switch"));
    expect(s.onCarry).toHaveBeenCalledWith(3, true);
  });

  it("pin button state and label", async () => {
    const s = setup();
    const pin = rowOf(4).getByRole("button", {
      name: "$100.00 is this category's default for future months. Click to clear it.",
    });
    expect(pin).toHaveAttribute("aria-pressed", "true");
    await userEvent.click(pin);
    expect(s.onPin).toHaveBeenCalledWith(4);
    expect(rowOf(3).getByRole("button", { name: /^Pin \$600\.00/ })).toHaveAttribute("aria-pressed", "false");
  });

  it("disables pin buttons while a pin is busy", () => {
    setup({ pinBusy: true });
    expect(rowOf(3).getByRole("button", { name: /^Pin / })).toBeDisabled();
  });

  it("footer remaining uses the U+2212 minus when over budget", () => {
    const all = budgetReportFixture().rows.map((r) => ({ ...r, spentMinor: (r.limitMinor ?? 0) + 100 }));
    setup({ all });
    const cell = within(screen.getByTestId("cap-total")).getAllByRole("cell").at(-2)!;
    expect(cell.textContent).toMatch(/^−\$/);
  });

  it("footer remaining at exactly zero is toned zero, not good", () => {
    const all = budgetReportFixture().rows.map((r) => ({ ...r, spentMinor: r.limitMinor ?? 0 }));
    setup({ all });
    const cell = within(screen.getByTestId("cap-total")).getAllByRole("cell").at(-2)!;
    expect(cell.textContent).toBe("$0.00");
    expect(cell.className).toMatch(/t_zero/);
    expect(cell.className).not.toMatch(/t_good/);
  });

  it("footer totals use all rows even when filtered", () => {
    const rows = budgetReportFixture().rows.filter((r) => r.categoryId === 3);
    setup({ rows });
    const foot = within(screen.getByTestId("cap-total"));
    expect(foot.getByText("Total")).toBeInTheDocument();
    expect(foot.getByText("$847.00")).toBeInTheDocument();
    expect(foot.getByText("$900.00")).toBeInTheDocument();
    expect(foot.getByText("$53.00")).toBeInTheDocument();
  });

  it("legend lists statuses, plus pin and carry when editable", () => {
    setup();
    const legend = within(screen.getByRole("list", { name: "Legend" }));
    expect(legend.getByText("On track")).toBeInTheDocument();
    expect(legend.getByText("80%+ spent")).toBeInTheDocument();
    expect(legend.getByText("Over")).toBeInTheDocument();
    expect(legend.getByText(/Pin = repeat every month/)).toBeInTheDocument();
    expect(legend.getByText(/Carry = roll leftover into next month/)).toBeInTheDocument();
  });

  it("view-only: inputs disabled, no pin buttons, carry disabled, legend without pin/carry entries", () => {
    setup({ canEdit: false });
    expect(screen.getByLabelText("Groceries budget")).toBeDisabled();
    expect(screen.queryByRole("button", { name: /^Pin |default for future months/ })).toBeNull();
    for (const sw of screen.getAllByRole("switch")) expect(sw).toBeDisabled();
    const legend = within(screen.getByRole("list", { name: "Legend" }));
    expect(legend.queryByText(/Pin =/)).toBeNull();
    expect(legend.queryByText(/Carry =/)).toBeNull();
  });
});
