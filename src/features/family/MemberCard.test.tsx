import { render, screen, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { describe, expect, test, vi } from "vitest";
import { familyFixture } from "../../test/fixtures";
import { MemberCard } from "./MemberCard";

const fam = familyFixture();
const sam = fam.members[0];
const jo = fam.members[1];

function setup(member = sam, over: Partial<{ ownedSavings: typeof fam.ownedSavings; ownedDebts: typeof fam.ownedDebts; busy: boolean }> = {}) {
  const onEvent = vi.fn();
  render(
    <MemberCard
      member={member}
      ownedSavings={over.ownedSavings ?? fam.ownedSavings}
      ownedDebts={over.ownedDebts ?? fam.ownedDebts}
      busy={over.busy ?? false}
      onEvent={onEvent}
    />,
  );
  return { onEvent };
}

const options = (el: HTMLElement) => within(el).getAllByRole("option").map((o) => o.textContent);

describe("MemberCard", () => {
  test("Sam Lee: budget role, goal role, debt chip and free pickers", () => {
    setup();
    const card = screen.getByRole("article", { name: "Sam Lee" });
    expect(within(card).getByText("SL")).toBeInTheDocument();
    expect(within(card).getByText("Partner since Mar 2026")).toBeInTheDocument();
    expect(screen.getByLabelText("Budget role for Sam Lee")).toHaveValue("Editor");
    expect(screen.getByLabelText("Role on Emergency fund for Sam Lee")).toHaveValue("Editor");
    expect(options(screen.getByLabelText("Add goal access for Sam Lee"))).toEqual(["Add", "Holiday"]);
    expect(within(card).getByText("Car loan")).toBeInTheDocument();
    expect(options(screen.getByLabelText("Add debt access for Sam Lee"))).toEqual(["Add", "Student loan"]);
  });

  test("shows Budget, Goals and Debts as three labelled rows", () => {
    setup();
    for (const label of ["Budget", "Goals", "Debts"]) expect(screen.getByRole("region", { name: label })).toBeInTheDocument();
    expect(within(screen.getByRole("region", { name: "Goals" })).getByText("Emergency fund")).toBeInTheDocument();
    expect(screen.queryByText(/Add goal access/)).toBeNull();
  });

  test("Jo: no access rows and both pickers", () => {
    setup(jo);
    const budget = screen.getByRole("region", { name: "Budget" });
    expect(within(budget).getByText("No access")).toBeInTheDocument();
    expect(within(screen.getByRole("region", { name: "Debts" })).getByLabelText("Add debt access for Jo")).toHaveValue("");
    expect(options(screen.getByLabelText("Add goal access for Jo"))).toEqual(["No access", "Emergency fund", "Holiday"]);
    expect(screen.queryByRole("button", { name: /^Remove (?!all ).* access for Jo$/ })).toBeNull();
  });

  test("events", async () => {
    const user = userEvent.setup();
    const { onEvent } = setup();
    await user.selectOptions(screen.getByLabelText("Budget role for Sam Lee"), "Viewer");
    expect(onEvent).toHaveBeenLastCalledWith({ kind: "budgetRole", role: "Viewer" });
    await user.click(screen.getByRole("button", { name: "Remove budget access for Sam Lee" }));
    expect(onEvent).toHaveBeenLastCalledWith({ kind: "revokeBudget" });
    const add = screen.getByLabelText("Add goal access for Sam Lee");
    await user.selectOptions(add, "Holiday");
    expect(onEvent).toHaveBeenLastCalledWith({ kind: "grantGoal", id: 2 });
    expect(add).toHaveValue("");
    await user.click(screen.getByRole("button", { name: "Remove Car loan access for Sam Lee" }));
    expect(onEvent).toHaveBeenLastCalledWith({ kind: "revokeDebt", id: 1 });
    await user.click(screen.getByRole("button", { name: "Remove all access for Sam Lee" }));
    expect(onEvent).toHaveBeenLastCalledWith({ kind: "removeAll" });
  });

  test("no pickers and no access when everything is shared", () => {
    setup(sam, { ownedSavings: [{ resourceId: 1, name: "Emergency fund" }], ownedDebts: [{ resourceId: 1, name: "Car loan" }] });
    expect(screen.queryByLabelText("Add goal access for Sam Lee")).toBeNull();
    expect(screen.queryByLabelText("Add debt access for Sam Lee")).toBeNull();
    expect(screen.queryByText("No access")).toBeNull();
  });

  test("busy disables every control", () => {
    setup(sam, { busy: true });
    const card = screen.getByRole("article", { name: "Sam Lee" });
    const controls = [...within(card).queryAllByRole("button"), ...within(card).queryAllByRole("combobox")];
    expect(controls.length).toBeGreaterThanOrEqual(7);
    for (const c of controls) expect(c).toBeDisabled();
  });
});
