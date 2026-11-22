import { describe, expect, test } from "vitest";
import { contributionsFixture, emptySavingsFixture, savingsFixture } from "../../test/fixtures";
import {
  archiveGoalMessage,
  canTransfer,
  canWrite,
  contributionRow,
  deleteGoalMessage,
  filterByName,
  goalKpis,
  goalView,
  transferBlocker,
  transferDestinations,
  transferSources,
} from "./goals";

const byId = (id: number) => savingsFixture().accounts.find((a) => a.id === id)!;

describe("goalKpis", () => {
  test("goal KPIs", () => {
    expect(goalKpis(savingsFixture())).toEqual([
      { label: "Total saved", value: "$6,020.00", meta: "3 goals", tone: null },
      { label: "Goal progress", value: "52%", meta: "of $11,500.00 target", tone: null },
      { label: "Still to go", value: "$5,800.00", meta: "to reach your goals", tone: null },
      { label: "Checking", value: "$2,450.00", meta: "available to allocate", tone: null },
    ]);
  });

  test("Checking tile uses a real minus sign when overdrawn", () => {
    const s = savingsFixture();
    s.checkingMinor = -12050;
    expect(goalKpis(s)[3].value).toBe("−$120.50");
  });

  test("Total saved counts only owned goals", () => {
    const s = savingsFixture();
    expect(goalKpis(s)[0].meta).toBe(`${s.accounts.filter((a) => a.isOwned).length} goals`);
  });

  test("goal KPIs on an empty account", () => {
    expect(goalKpis(emptySavingsFixture())).toEqual([
      { label: "Total saved", value: "$0.00", meta: "0 goals", tone: null },
      { label: "Goal progress", value: "—", meta: "no targets set", tone: null },
      { label: "Still to go", value: "—", meta: "no goals yet", tone: null },
      { label: "Checking", value: "$0.00", meta: "available to allocate", tone: null },
    ]);
  });

  test("goal KPIs when every goal is met", () => {
    const s = savingsFixture();
    s.accounts = [byId(2)];
    const [saved, progress, togo] = goalKpis(s);
    expect(saved.meta).toBe("1 goal");
    expect(progress).toMatchObject({ value: "100%", tone: "up" });
    expect(togo).toEqual({ label: "Still to go", value: "$0.00", meta: "all goals met", tone: "up" });
  });
});

describe("goalView", () => {
  test("goal views", () => {
    const s = savingsFixture();
    const g1 = goalView(byId(1), s);
    expect(g1.meta).toBe("42% funded · $5,800.00 to go");
    expect(g1.tags).toEqual([]);
    expect(g1.canManage).toBe(true);
    expect(g1.targetText).toBe("$10,000.00");
    const g2 = goalView(byId(2), s);
    expect(g2.meta).toBe("Goal reached");
    expect(g2.tags).toEqual(["Funded"]);
    expect(g2.funded).toBe(true);
    const g3 = goalView(byId(3), s);
    expect(g3.meta).toBe("Open-ended goal");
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
    expect(src[4].label).toBe("Goal · House deposit — shared ($9,000.00)");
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
    expect(transferBlocker(s)).toBeNull();
    expect(transferBlocker(emptySavingsFixture())).toBe("Create a goal first, then move money into it");
    const one = { ...savingsFixture(), checkingMinor: 0, destinations: savingsFixture().destinations.slice(0, 1) };
    expect(transferBlocker(one)).toBe("Checking is empty — add income, or a second goal to move money between goals");
    const none = { ...savingsFixture(), destinations: [] };
    expect(transferBlocker(none)).toBe("None of your goals can receive money (shared view-only or archived)");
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
