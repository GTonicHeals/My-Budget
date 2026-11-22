import type { AccountsState, SavingsAccount } from "../../api/types";
import { formatMoney, plural } from "../../ui/format";
import type { Tile } from "../../ui/KpiTiles";

export function signedMoney(v: number): string {
  return formatMoney(v, { sign: v < 0 });
}

export function accountKpis(a: AccountsState): Tile[] {
  const n = a.owned.length;
  return [
    { label: "Total assets", value: formatMoney(a.totalAssetsMinor), meta: "checking + savings", tone: null },
    {
      label: "Net worth",
      value: signedMoney(a.netWorthMinor),
      meta: a.debtTotalMinor > 0 ? `after ${formatMoney(a.debtTotalMinor)} debt` : "no debts",
      tone: a.netWorthMinor >= 0 ? "up" : "down",
    },
    {
      label: "Checking",
      value: signedMoney(a.checkingMinor),
      meta: "spendable balance",
      tone: a.checkingMinor < 0 ? "down" : null,
    },
    {
      label: "Savings",
      value: formatMoney(a.savingsTotalMinor),
      meta: `${n} ${plural(n, "goal", "goals")}`,
      tone: null,
    },
  ];
}

export interface AccountCard {
  id: number;
  name: string;
  balanceText: string;
  shared: boolean;
  barPct: number | null;
  done: boolean;
  meta: string;
}

export function accountCard(p: SavingsAccount, shared: boolean): AccountCard {
  const hasTarget = p.targetMinor !== null && p.targetMinor > 0 && p.progress !== null;
  const pct = p.progress === null ? 0 : Math.round(p.progress * 100);
  return {
    id: p.id,
    name: p.name,
    balanceText: formatMoney(p.balanceMinor),
    shared,
    barPct: hasTarget ? Math.min(pct, 100) : null,
    done: hasTarget && pct >= 100,
    meta: hasTarget ? `${pct}% of ${formatMoney(p.targetMinor ?? 0)} target` : "Open-ended",
  };
}
