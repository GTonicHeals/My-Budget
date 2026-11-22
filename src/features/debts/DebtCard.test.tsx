import { screen, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { http, HttpResponse } from "msw";
import { describe, expect, test, vi } from "vitest";
import { debtsFixture, paymentsFixture } from "../../test/fixtures";
import { renderWithProviders } from "../../test/render";
import { server } from "../../test/server";
import { DebtCard } from "./DebtCard";
import type { Debt } from "../../api/types";

const state = debtsFixture();
const all = [...state.owned, ...state.shared];
const debtById = (id: number) => all.find((d) => d.id === id)!;

function setup(d: Debt) {
  const onAction = vi.fn();
  const onEditPayment = vi.fn();
  let gets = 0;
  server.use(
    http.get("/api/debts/:id/payments", () => {
      gets++;
      return HttpResponse.json(paymentsFixture());
    }),
  );
  const view = renderWithProviders(<DebtCard debt={d} onAction={onAction} onEditPayment={onEditPayment} />);
  return { onAction, onEditPayment, gets: () => gets, ...view };
}

describe("DebtCard", () => {
  test("active debt: ring, badge, balance, ETA and actions", () => {
    setup(debtById(1));
    const card = screen.getByRole("article", { name: "Car loan" });
    expect(within(card).getByText("30%")).toBeInTheDocument();
    expect(within(card).getByText("Great start!")).toBeInTheDocument();
    expect(within(card).getByText("$8,400.00")).toBeInTheDocument();
    expect(within(card).getByText("of $12,000.00 original")).toBeInTheDocument();
    expect(within(card).getByText(/Debt-free/)).toBeInTheDocument();
    expect(within(card).getByText("March 2028")).toBeInTheDocument();
    for (const n of ["Payment", "Reconcile Car loan", "Edit Car loan", "Archive Car loan"]) {
      expect(within(card).getByRole("button", { name: n })).toBeInTheDocument();
    }
  });

  test("paid-off debt", () => {
    setup(debtById(2));
    expect(screen.getByText("Debt free!")).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Paid off" })).toBeDisabled();
    expect(screen.queryByText(/Debt-free/)).not.toBeInTheDocument();
  });

  test("no ETA copy", () => {
    setup(debtById(3));
    expect(screen.getByText("No automated payments yet")).toBeInTheDocument();
    expect(screen.queryByText("Great start!")).not.toBeInTheDocument();
  });

  test("shared debt can pay but not manage", () => {
    setup(debtById(4));
    expect(screen.getByText("Shared")).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Payment" })).toBeEnabled();
    expect(screen.queryByRole("button", { name: "Edit Family loan" })).not.toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Archive Family loan" })).not.toBeInTheDocument();
  });

  test("payment actions call onAction", async () => {
    const { onAction } = setup(debtById(1));
    await userEvent.click(screen.getByRole("button", { name: "Payment" }));
    expect(onAction).toHaveBeenCalledWith("pay", debtById(1));
    await userEvent.click(screen.getByRole("button", { name: "Archive Car loan" }));
    expect(onAction).toHaveBeenCalledWith("archive", debtById(1));
  });

  test("payment history is lazy and signed", async () => {
    const { gets, onEditPayment } = setup(debtById(1));
    expect(gets()).toBe(0);
    await userEvent.click(screen.getByRole("button", { name: "Payment history" }));
    expect(await screen.findAllByText("−$300.00")).toHaveLength(2);
    expect(screen.getByText("Paycheck")).toBeInTheDocument();
    expect(screen.getByText("Reconciled")).toBeInTheDocument();
    expect(screen.getByText("+$120.00")).toBeInTheDocument();
    const edits = screen.getAllByRole("button", { name: "Edit entry" });
    expect(edits).toHaveLength(1);
    await userEvent.click(edits[0]);
    expect(onEditPayment).toHaveBeenCalledWith(debtById(1), paymentsFixture()[0]);
  });

  test("ring svg has no NaN", () => {
    const { container } = setup({ ...debtById(3), progress: null });
    expect(container.querySelector("svg")!.innerHTML).not.toMatch(/NaN/);
  });
});
