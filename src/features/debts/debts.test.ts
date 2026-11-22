import { describe, expect, test } from "vitest";
import { debtsFixture, emptyDebtsFixture, paymentsFixture } from "../../test/fixtures";
import { debtKpis, debtView, editPaymentAvailableMinor, paymentRow, ringOffset, archiveDebtMessage } from "./debts";

const byId = (id: number) => debtsFixture().owned.find((d) => d.id === id)!;
const payment = (id: number) => paymentsFixture().find((p) => p.id === id)!;

describe("debtKpis", () => {
  test("debt KPIs", () => {
    expect(debtKpis(debtsFixture())).toEqual([
      { label: "Total owed", value: "$26,400.00", meta: "3 debts you own", tone: "down" },
      { label: "Paid off", value: "$6,100.00", meta: "since you started", tone: "up" },
      { label: "Payoff progress", value: "19%", meta: "of $32,500.00 original", tone: null },
      { label: "Cleared", value: "1", meta: "debt fully paid", tone: "up" },
    ]);
  });

  test("debt KPIs on an empty account", () => {
    expect(debtKpis(emptyDebtsFixture())).toEqual([
      { label: "Total owed", value: "$0.00", meta: "0 debts you own", tone: "up" },
      { label: "Paid off", value: "$0.00", meta: "since you started", tone: "up" },
      { label: "Payoff progress", value: "—", meta: "no debts yet", tone: null },
      { label: "Cleared", value: "0", meta: "debts fully paid", tone: null },
    ]);
  });
});

describe("debtView", () => {
  test("debt views", () => {
    const a = debtView(byId(1));
    expect(a).toMatchObject({ pct: 30, fillPct: 30, badge: "Great start!", eta: { month: "March 2028" } });
    expect(a.balanceText).toBe("$8,400.00");
    expect(a.originalText).toBe("of $12,000.00 original");
    expect(debtView(byId(2))).toMatchObject({ pct: 100, badge: "Debt free!", eta: null });
    expect(debtView(byId(3))).toMatchObject({ pct: 0, fillPct: 0, badge: null, eta: { none: true } });
  });

  test("null progress is zero", () => {
    expect(debtView({ ...byId(3), progress: null })).toMatchObject({ pct: 0, fillPct: 0 });
  });

  test("fill is capped at 100", () => {
    expect(debtView({ ...byId(1), progress: 1.2 })).toMatchObject({ pct: 120, fillPct: 100 });
  });
});

test("ring offset", () => {
  expect(ringOffset(30)).toBe("149.5");
  expect(ringOffset(100)).toBe("0.0");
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
