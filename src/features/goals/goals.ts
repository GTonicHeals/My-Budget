import type {
  ContributionSource,
  SavingsAccount,
  SavingsContribution,
  SavingsState,
} from "../../api/types";
import { formatShortDate } from "../../ui/dates";
import { formatMoney, plural } from "../../ui/format";
import type { HistoryRow } from "../../ui/HistoryList";
import type { Tile } from "../../ui/KpiTiles";

const MINUS = "\u2212";

export function goalKpis(s: SavingsState): Tile[] {
  const owned = s.accounts.filter((a) => a.isOwned);
  const totBal = owned.reduce((n, a) => n + a.balanceMinor, 0);
  const targeted = owned.filter((a) => (a.targetMinor ?? 0) > 0);
  const totTarget = targeted.reduce((n, a) => n + (a.targetMinor ?? 0), 0);
  const n = owned.length;

  const pct = totTarget > 0 ? Math.round(Math.min(totBal / totTarget, 1) * 100) : null;
  const remaining = targeted.reduce(
    (sum, a) => sum + (a.remainingMinor ?? (a.targetMinor ?? 0) - a.balanceMinor),
    0,
  );

  const togo: Tile =
    targeted.length === 0
      ? { label: "Still to go", value: "—", meta: "no goals yet", tone: null }
      : remaining <= 0
        ? { label: "Still to go", value: formatMoney(0), meta: "all goals met", tone: "up" }
        : { label: "Still to go", value: formatMoney(remaining), meta: "to reach your goals", tone: null };

  return [
    { label: "Total saved", value: formatMoney(totBal), meta: `${n} ${plural(n, "goal", "goals")}`, tone: null },
    {
      label: "Goal progress",
      value: pct === null ? "—" : `${pct}%`,
      meta: pct === null ? "no targets set" : `of ${formatMoney(totTarget)} target`,
      tone: pct !== null && pct >= 100 ? "up" : null,
    },
    togo,
    { label: "Checking", value: formatMoney(s.checkingMinor, { sign: s.checkingMinor < 0 }), meta: "available to allocate", tone: null },
  ];
}

export function canWrite(p: SavingsAccount, s: SavingsState): boolean {
  return p.isOwned || s.destinations.some((d) => d.id === p.id);
}

export interface GoalView {
  pct: number;
  fillPct: number;
  hasTarget: boolean;
  funded: boolean;
  balanceText: string;
  targetText: string | null;
  meta: string;
  tags: string[];
  canWrite: boolean;
  canManage: boolean;
  canWithdraw: boolean;
}

export function goalView(p: SavingsAccount, s: SavingsState): GoalView {
  const hasTarget = p.targetMinor !== null && p.targetMinor > 0;
  const funded = hasTarget && p.balanceMinor >= (p.targetMinor ?? 0);
  const pct = p.progress === null ? 0 : Math.round(p.progress * 100);
  const fillPct = p.progress === null ? 0 : Math.min(p.progress * 100, 100);
  const writable = canWrite(p, s);

  let meta: string;
  if (!hasTarget) meta = "Open-ended goal";
  else if (funded) meta = "Goal reached";
  else {
    meta = `${pct}% funded`;
    if ((p.remainingMinor ?? 0) > 0) meta += ` · ${formatMoney(p.remainingMinor ?? 0)} to go`;
  }

  const tags: string[] = [];
  if (funded) tags.push("Funded");
  if (!p.isOwned) tags.push("Shared");
  if (!writable) tags.push("View only");

  return {
    pct,
    fillPct,
    hasTarget,
    funded,
    balanceText: formatMoney(p.balanceMinor),
    targetText: p.targetMinor === null ? null : formatMoney(p.targetMinor),
    meta,
    tags,
    canWrite: writable,
    canManage: p.isOwned,
    canWithdraw: writable && p.balanceMinor > 0,
  };
}

export interface TransferSource {
  value: string;
  kind: "Checking" | "Savings";
  id: number;
  label: string;
  maxMinor: number;
}

export function transferSources(s: SavingsState): TransferSource[] {
  const out: TransferSource[] = [];
  if (s.checkingMinor > 0) {
    out.push({
      value: "Checking:0",
      kind: "Checking",
      id: 0,
      label: `Checking · ${formatMoney(s.checkingMinor)} available`,
      maxMinor: s.checkingMinor,
    });
  }
  for (const g of s.accounts) {
    if (!canWrite(g, s) || g.balanceMinor <= 0) continue;
    out.push({
      value: `Savings:${g.id}`,
      kind: "Savings",
      id: g.id,
      label: `Goal · ${g.name}${g.isOwned ? "" : " — shared"} (${formatMoney(g.balanceMinor)})`,
      maxMinor: g.balanceMinor,
    });
  }
  return out;
}

export function transferDestinations(
  s: SavingsState,
  source: TransferSource | undefined,
): { id: number; label: string }[] {
  return s.destinations
    .filter((d) => !(source?.kind === "Savings" && source.id === d.id))
    .map((d) => ({
      id: d.id,
      label: d.isOwned ? d.name : `${d.name} · ${d.ownerDisplayName ?? "shared"}`,
    }));
}

export function canTransfer(s: SavingsState): boolean {
  const dest = s.destinations.length;
  return (s.checkingMinor > 0 && dest >= 1) || dest >= 2;
}

export function transferBlocker(s: SavingsState): string | null {
  if (canTransfer(s)) return null;
  if (s.destinations.length === 0) {
    return s.accounts.length === 0
      ? "Create a goal first, then move money into it"
      : "None of your goals can receive money (shared view-only or archived)";
  }
  return "Checking is empty — add income, or a second goal to move money between goals";
}

export const SOURCE_LABEL: Record<ContributionSource, string> = {
  Manual: "Manual",
  Paycheck: "Paycheck",
  Transfer: "Transfer",
  IncomeAllocation: "Allocated",
  Spend: "Spent",
  Reconciliation: "Reconciled",
};

export function contributionRow(c: SavingsContribution, writable: boolean): HistoryRow {
  const neg = c.amountMinor < 0;
  return {
    id: c.id,
    dateText: formatShortDate(c.date),
    label: SOURCE_LABEL[c.source],
    note: c.note,
    amountText: (neg ? MINUS : "+") + formatMoney(Math.abs(c.amountMinor)),
    tone: neg ? "neg" : "pos",
    editable: writable && c.source === "Manual",
  };
}

export function archiveGoalMessage(p: SavingsAccount): string {
  return p.balanceMinor > 0
    ? `Archive “${p.name}”? Its ${formatMoney(p.balanceMinor)} balance is hidden from your list and net worth. History is kept and you can restore it.`
    : `Archive “${p.name}”? It’s hidden from your list; history is kept and you can restore it.`;
}

export function deleteGoalMessage(name: string): string {
  return `Permanently delete “${name}”? Its balance, full history, and matching ledger transfers are removed. This cannot be undone.`;
}

export function filterByName<T extends { name: string }>(items: T[], q: string): T[] {
  const needle = q.trim().toLowerCase();
  if (!needle) return items;
  return items.filter((i) => i.name.toLowerCase().includes(needle));
}
