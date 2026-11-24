import { describe, expect, test } from "vitest";
import { debtsFixture, emptyDebtsFixture, paymentsFixture } from "../../test/fixtures";
import { debtStats, debtView, editPaymentAvailableMinor, paymentRow, archiveDebtMessage } from "./debts";

const byId = (id: number) => debtsFixture().owned.find((d) => d.id === id)!;
const payment = (id: number) => paymentsFixture().find((p) => p.id === id)!;

describe("debtStats", () => {
  test("owed, paid off and progress", () => {
    expect(debtStats(debtsFixture())).toEqual([
      { label: "Owed", value: "$26,400" },
      { label: "Paid off", value: "$6,100" },
      { label: "Progress", value: "19%" },
    ]);
  });

  test("empty account shows a dash for progress", () => {
    expect(debtStats(emptyDebtsFixture())).toEqual([
      { label: "Owed", value: "$0" },
      { label: "Paid off", value: "$0" },
      { label: "Progress", value: "—" },
    ]);
  });
});

describe("debtView", () => {
  test("debt views", () => {
    const a = debtView(byId(1));
    expect(a).toMatchObject({ pct: 30, fillPct: 30, eta: "March 2028" });
    expect(a.balanceText).toBe("$8,400.00");
    expect(a.paidText).toBe("$3,600.00 of $12,000.00");
    expect(debtView(byId(2))).toMatchObject({ pct: 100, eta: null });
    expect(debtView(byId(3))).toMatchObject({ pct: 0, fillPct: 0, eta: null });
  });

  test("null progress is zero", () => {
    expect(debtView({ ...byId(3), progress: null })).toMatchObject({ pct: 0, fillPct: 0 });
  });

  test("fill is capped at 100", () => {
    expect(debtView({ ...byId(1), progress: 1.2 })).toMatchObject({ pct: 120, fillPct: 100 });
  });
});

describe("paymentRow", () => {
  test("payment rows", () => {
    expect(paymentRow(payment(201))).toMatchObject({
      dateText: "Nov 1",
      label: "Manual",
      note: "November",
      amountText: "−$300.00",
      tone: "pos",
      editable: true,
    });
    expect(paymentRow(payment(202))).toMatchObject({ label: "Paycheck", editable: false });
    expect(paymentRow(payment(203))).toMatchObject({ label: "Reconciled", amountText: "+$120.00", tone: "neg" });
  });
});

test("edit payment available", () => {
  expect(editPaymentAvailableMinor(byId(1), payment(201))).toBe(870000);
});

test("archive message", () => {
  expect(archiveDebtMessage("Car loan")).toBe(
    "Archive “Car loan”? It’s hidden from your list; payment history is kept and you can restore it.",
  );
});
