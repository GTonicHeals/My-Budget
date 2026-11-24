import { render, screen, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { useState } from "react";
import { describe, expect, it, vi } from "vitest";
import type { BudgetReportRow } from "../../api/types";
import { budgetReportFixture } from "../../test/fixtures";
import { CapSheet } from "./CapSheet";
import { draftOf, type CapDraft } from "./plan";

const rows = budgetReportFixture().rows;
const byId = (id: number) => rows.find((r) => r.categoryId === id)!;

function setup({ id = 3, canEdit = true, pinBusy = false, draft }: { id?: number; canEdit?: boolean; pinBusy?: boolean; draft?: CapDraft } = {}) {
  const spies = { onDraft: vi.fn(), onCommit: vi.fn(), onCarry: vi.fn(), onPin: vi.fn(), onClose: vi.fn() };
  function Harness() {
    const row: BudgetReportRow = byId(id);
    const [d, setD] = useState<CapDraft>(draft ?? draftOf(row));
    return (
      <CapSheet
        row={row}
        draft={d}
        canEdit={canEdit}
        pinBusy={pinBusy}
        {...spies}
        onDraft={(rid, nd) => {
          spies.onDraft(rid, nd);
          setD(nd);
        }}
      />
    );
  }
  render(<Harness />);
  return spies;
}

const dialog = () => within(screen.getByRole("dialog"));

describe("CapSheet", () => {
  it("is a dialog titled with the category name holding the budget, pin and carry controls", () => {
    setup();
    expect(screen.getByRole("dialog", { name: "Groceries" })).toBeInTheDocument();
    const input = dialog().getByLabelText("Groceries budget") as HTMLInputElement;
    expect(input.value).toBe("600");
    expect(input).toHaveAttribute("inputmode", "decimal");
    expect(dialog().getByRole("switch", { name: "Repeat every month" })).toHaveAttribute("aria-checked", "false");
    expect(dialog().getByRole("switch", { name: "Roll over leftover" })).toHaveAttribute("aria-checked", "false");
  });

  it("typing calls onDraft; blur and Enter call onCommit", async () => {
    const s = setup({ id: 5 });
    const input = dialog().getByLabelText("Dining budget");
    await userEvent.type(input, "5");
    expect(s.onDraft).toHaveBeenLastCalledWith(5, { limit: "2505", carry: true });
    await userEvent.tab();
    expect(s.onCommit).toHaveBeenCalledWith(5);
    s.onCommit.mockClear();
    await userEvent.type(dialog().getByLabelText("Dining budget"), "{Enter}");
    expect(s.onCommit).toHaveBeenCalledWith(5);
  });

  it("carry switch calls onCarry", async () => {
    const s = setup();
    await userEvent.click(dialog().getByRole("switch", { name: "Roll over leftover" }));
    expect(s.onCarry).toHaveBeenCalledWith(3, true);
  });

  it("carry is disabled with no cap", () => {
    setup({ id: 6 });
    expect(dialog().getByRole("switch", { name: "Roll over leftover" })).toBeDisabled();
  });

  it("pin switch reflects the default and calls onPin", async () => {
    const s = setup({ id: 4 });
    const pin = dialog().getByRole("switch", { name: "Repeat every month" });
    expect(pin).toHaveAttribute("aria-checked", "true");
    await userEvent.click(pin);
    expect(s.onPin).toHaveBeenCalledWith(4);
  });

  it("pin is disabled while a pin is busy", () => {
    setup({ pinBusy: true });
    expect(dialog().getByRole("switch", { name: "Repeat every month" })).toBeDisabled();
  });

  it("an unpinned row with another default names it", () => {
    setup({ id: 4, draft: { limit: "120", carry: false } });
    expect(dialog().getByRole("switch", { name: "Repeat every month" })).toHaveAttribute("aria-checked", "false");
    expect(dialog().getByText("Default $100")).toBeInTheDocument();
  });

  it("shows the rolled-over amount under the carry switch", () => {
    setup({ id: 5 });
    expect(dialog().getByText("−$50 rolled over")).toBeInTheDocument();
  });

  it("weekly breakdown carries the basis and pace", () => {
    setup();
    const w = within(dialog().getByRole("group", { name: "This week" }));
    expect(w.getByText("$90 left")).toBeInTheDocument();
    expect(w.getByText("of $150 · from $214.29 left over 10 days · on pace")).toBeInTheDocument();
  });

  it("no weekly breakdown without ShowWeekly", () => {
    setup({ id: 4 });
    expect(dialog().queryByRole("group", { name: "This week" })).toBeNull();
  });

  it("closing commits the draft first, then closes", async () => {
    const s = setup();
    await userEvent.keyboard("{Escape}");
    expect(s.onCommit).toHaveBeenCalledWith(3);
    expect(s.onClose).toHaveBeenCalledTimes(1);
  });

  it("read-only: controls disabled, closing never commits", async () => {
    const s = setup({ canEdit: false });
    expect(dialog().getByLabelText("Groceries budget")).toBeDisabled();
    for (const sw of dialog().getAllByRole("switch")) expect(sw).toBeDisabled();
    await userEvent.keyboard("{Escape}");
    expect(s.onClose).toHaveBeenCalledTimes(1);
    expect(s.onCommit).not.toHaveBeenCalled();
    expect(s.onCarry).not.toHaveBeenCalled();
    expect(s.onPin).not.toHaveBeenCalled();
  });
});
