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

function setup({
  id = 3,
  canEdit = true,
  pinBusy = false,
  weeklyEditable = canEdit,
  draft,
  rowOver,
}: { id?: number; canEdit?: boolean; pinBusy?: boolean; weeklyEditable?: boolean; draft?: CapDraft; rowOver?: Partial<BudgetReportRow> } = {}) {
  const spies = { onDraft: vi.fn(), onCommit: vi.fn(), onCarry: vi.fn(), onCarryOn: vi.fn(), onCarryChange: vi.fn(), onPin: vi.fn(), onWeekly: vi.fn(), onClose: vi.fn() };
  function Harness() {
    const row: BudgetReportRow = { ...byId(id), ...rowOver };
    const [d, setD] = useState<CapDraft>(draft ?? draftOf(row));
    return (
      <CapSheet
        row={row}
        draft={d}
        canEdit={canEdit}
        pinBusy={pinBusy}
        weeklyEditable={weeklyEditable}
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

  it("turning roll-over on calls onCarryOn, not onCarry", async () => {
    const s = setup();
    await userEvent.click(dialog().getByRole("switch", { name: "Roll over leftover" }));
    expect(s.onCarryOn).toHaveBeenCalledWith(3);
    expect(s.onCarry).not.toHaveBeenCalled();
  });

  it("turning it off still calls onCarry(id, false)", async () => {
    const s = setup({ id: 5 });
    await userEvent.click(dialog().getByRole("switch", { name: "Roll over leftover" }));
    expect(s.onCarry).toHaveBeenCalledWith(5, false);
    expect(s.onCarryOn).not.toHaveBeenCalled();
  });

  it("has no Change row while roll-over is off", () => {
    setup();
    expect(dialog().queryByRole("button", { name: /Change/ })).toBeNull();
  });

  it("Change row shows the rolled-over amount and calls onCarryChange", async () => {
    const s = setup({ id: 5 });
    await userEvent.click(dialog().getByRole("button", { name: "−$50 rolled over · Change" }));
    expect(s.onCarryChange).toHaveBeenCalledWith(5);
  });

  it("Change row says Nothing rolled over at zero", () => {
    setup({ id: 5, rowOver: { carryOverMinor: 0 } });
    expect(dialog().getByRole("button", { name: "Nothing rolled over · Change" })).toBeInTheDocument();
  });

  it("Change row sits between the roll-over and weekly switches", () => {
    setup({ id: 5 });
    const list = dialog().getByRole("switch", { name: "Roll over leftover" }).parentElement!;
    const labels = Array.from(list.children).map((el) => el.getAttribute("aria-label") ?? el.textContent);
    expect(labels).toEqual(["Repeat every month", "Roll over leftover", "−$50 rolled over · Change", "Show weekly"]);
  });

  it("Change row is disabled read-only", () => {
    setup({ id: 5, canEdit: false });
    expect(dialog().getByRole("button", { name: "−$50 rolled over · Change" })).toBeDisabled();
  });

  it("carry is disabled with no cap", () => {
    setup({ id: 6 });
    expect(dialog().getByRole("switch", { name: "Roll over leftover" })).toBeDisabled();
  });

  it("Show weekly sits right under Roll over leftover, reflects the category and calls onWeekly", async () => {
    const s = setup();
    const switches = dialog().getAllByRole("switch").map((el) => el.getAttribute("aria-label"));
    expect(switches).toEqual(["Repeat every month", "Roll over leftover", "Show weekly"]);
    const weekly = dialog().getByRole("switch", { name: "Show weekly" });
    expect(weekly).toHaveAttribute("aria-checked", "true");
    await userEvent.click(weekly);
    expect(s.onWeekly).toHaveBeenCalledWith(3, false);
  });

  it("Show weekly works without a budget and says it needs one once on", async () => {
    const s = setup({ id: 6 });
    const weekly = dialog().getByRole("switch", { name: "Show weekly" });
    expect(weekly).toHaveAttribute("aria-checked", "false");
    expect(weekly).toBeEnabled();
    expect(dialog().queryByText("Shows once there's a budget")).toBeNull();
    await userEvent.click(weekly);
    expect(s.onWeekly).toHaveBeenCalledWith(6, true);
  });

  it("an opted-in category with no budget explains why there's no weekly line", () => {
    setup({ id: 6, rowOver: { showWeekly: true } });
    expect(dialog().getByText("Shows once there's a budget")).toBeInTheDocument();
  });

  it("Show weekly is disabled when not editable", () => {
    setup({ weeklyEditable: false });
    expect(dialog().getByRole("switch", { name: "Show weekly" })).toBeDisabled();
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
