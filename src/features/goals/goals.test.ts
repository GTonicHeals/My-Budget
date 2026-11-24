import { describe, expect, test } from "vitest";
import { contributionsFixture, emptySavingsFixture, savingsFixture } from "../../test/fixtures";
import {
  archiveGoalMessage,
  canTransfer,
  canWrite,
  contributionRow,
  deleteGoalMessage,
  filterByName,
  goalStats,
  goalView,
  transferDestinations,
  transferSources,
} from "./goals";

const byId = (id: number) => savingsFixture().accounts.find((a) => a.id === id)!;

describe("goalStats", () => {
  test("saved, target and available", () => {
    expect(goalStats(savingsFixture())).toEqual([
      { label: "Saved", value: "$6,020" },
      { label: "Target", value: "$11,500" },
      { label: "Available", value: "$2,450" },
    ]);
  });

  test("Available uses a real minus sign and the over tone when overdrawn", () => {
    const s = savingsFixture();
    s.checkingMinor = -12050;
    expect(goalStats(s)[2]).toEqual({ label: "Available", value: "−$120.50", tone: "over" });
  });

  test("Saved counts only owned goals", () => {
    const s = savingsFixture();
    s.accounts = s.accounts.filter((a) => !a.isOwned);
    expect(goalStats(s)[0].value).toBe("$0");
  });

  test("no targets shows a dash", () => {
    const s = savingsFixture();
    s.accounts = [byId(3)];
    expect(goalStats(s)[1].value).toBe("—");
  });
});

describe("goalView", () => {
  test("goal views", () => {
    const s = savingsFixture();
    const g1 = goalView(byId(1), s);
    expect(g1.tags).toEqual([]);
    expect(g1.canManage).toBe(true);
    expect(g1.targetText).toBe("$10,000.00");
    const g2 = goalView(byId(2), s);
    expect(g2.tags).toEqual([]);
    expect(g2.funded).toBe(true);
    const g3 = goalView(byId(3), s);
    expect(g3.targetText).toBeNull();
    expect(g3.pct).toBe(0);
    expect(g3.fillPct).toBe(0);
    expect(g3.hasTarget).toBe(false);
  });

  test("shared goals: editor vs view only", () => {
    const s = savingsFixture();
    const g4 = goalView(byId(4), s);
    expect(g4).toMatchObject({ tags: ["Shared"], canWrite: true, canManage: false, canWithdraw: true });
    const g5 = goalView(byId(5), s);
    expect(g5).toMatchObject({ tags: ["Shared", "View only"], canWrite: false, canManage: false, canWithdraw: false });
    expect(canWrite(byId(5), s)).toBe(false);
  });

  test("progress above 1 clamps the fill", () => {
    const g = { ...byId(1), progress: 1.3 };
    const v = goalView(g, savingsFixture());
    expect(v.pct).toBe(130);
    expect(v.fillPct).toBe(100);
  });
});

describe("transfers", () => {
  test("transfer sources skip empty and view-only goals", () => {
    const src = transferSources(savingsFixture());
    expect(src.map((x) => x.value)).toEqual(["Checking:0", "Savings:1", "Savings:2", "Savings:3", "Savings:4"]);
    expect(src[0].label).toBe("Checking · $2,450.00 available");
    expect(src[4].label).toBe("Goal · House deposit · shared ($9,000.00)");
  });

  test("destinations exclude the source goal", () => {
    const s = savingsFixture();
    const src = transferSources(s).find((x) => x.value === "Savings:1");
    const dest = transferDestinations(s, src);
    expect(dest.map((d) => d.id)).toEqual([2, 3, 4]);
    expect(dest.find((d) => d.id === 4)!.label).toBe("House deposit · Sam");
    expect(transferDestinations(s, undefined)).toHaveLength(4);
  });

  test("can transfer and blockers", () => {
    const s = savingsFixture();
    expect(canTransfer(s)).toBe(true);
    expect(canTransfer(emptySavingsFixture())).toBe(false);
    const one = { ...savingsFixture(), checkingMinor: 0, destinations: savingsFixture().destinations.slice(0, 1) };
    expect(canTransfer(one)).toBe(false);
  });
});

describe("history and messages", () => {
  test("contribution rows", () => {
    const c = contributionsFixture();
    expect(contributionRow(c[0], true)).toEqual({
      id: 101,
      dateText: "Nov 3",
      label: "Manual",
      note: "Bonus",
      amountText: "+$500.00",
      tone: "pos",
      editable: true,
    });
    expect(contributionRow(c[2], true)).toMatchObject({
      label: "Reconciled",
      amountText: "−$50.00",
      tone: "neg",
      editable: false,
    });
    expect(contributionRow(c[0], false).editable).toBe(false);
  });

  test("archive and delete messages", () => {
    expect(archiveGoalMessage(byId(1))).toBe(
      "Archive “Emergency fund”? Its $4,200.00 balance is hidden from your list and net worth. History is kept and you can restore it.",
    );
    const old = savingsFixture().archived.find((a) => a.id === 9)!;
    expect(archiveGoalMessage(old)).toBe("Archive “Old laptop”? It’s hidden from your list; history is kept and you can restore it.");
    expect(deleteGoalMessage("Holiday")).toBe(
      "Permanently delete “Holiday”? Its balance, full history, and matching ledger transfers are removed. This cannot be undone.",
    );
  });

  test("filter by name", () => {
    const items = savingsFixture().accounts;
    expect(filterByName(items, "  hol ").map((i) => i.name)).toEqual(["Holiday"]);
    expect(filterByName(items, "")).toHaveLength(5);
  });
});
