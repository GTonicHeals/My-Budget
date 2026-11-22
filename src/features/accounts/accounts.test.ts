import { describe, expect, test } from "vitest";
import { accountsFixture } from "../../test/fixtures";
import { accountCard, accountKpis, signedMoney } from "./accounts";

describe("accountKpis", () => {
  test("account KPIs", () => {
    expect(accountKpis(accountsFixture())).toEqual([
      { label: "Total assets", value: "$8,470.00", meta: "checking + savings", tone: null },
      { label: "Net worth", value: "−$17,930.00", meta: "after $26,400.00 debt", tone: "down" },
      { label: "Checking", value: "$2,450.00", meta: "spendable balance", tone: null },
      { label: "Savings", value: "$6,020.00", meta: "3 goals", tone: null },
    ]);
  });

  test("account KPIs: no debts, overdrawn", () => {
    const k = accountKpis({ ...accountsFixture(), debtTotalMinor: 0, netWorthMinor: 50000, checkingMinor: -1200 });
    expect(k[1]).toMatchObject({ value: "$500.00", meta: "no debts", tone: "up" });
    expect(k[2]).toMatchObject({ value: "−$12.00", tone: "down" });
  });
});

test("signedMoney never prefixes +", () => {
  expect(signedMoney(500)).toBe("$5.00");
  expect(signedMoney(-500)).toBe("−$5.00");
});

describe("accountCard", () => {
  const goals = accountsFixture().owned;
  test("account cards", () => {
    expect(accountCard(goals[0], false)).toMatchObject({
      id: 1,
      balanceText: "$4,200.00",
      shared: false,
      barPct: 42,
      done: false,
      meta: "42% of $10,000.00 target",
    });
    expect(accountCard(goals[1], false)).toMatchObject({ barPct: 100, done: true });
    expect(accountCard(goals[2], true)).toMatchObject({ barPct: null, done: false, meta: "Open-ended", shared: true });
  });
});
