import type { Debt, DebtMilestone, DebtPayment, DebtState } from "../../api/types";
import { formatShortDate, monthName, parseLocalDate } from "../../ui/dates";
import { formatMoney, plural } from "../../ui/format";
import type { HistoryRow } from "../../ui/HistoryList";
import type { Tile } from "../../ui/KpiTiles";
import { SOURCE_LABEL } from "../goals/goals";

const MINUS = "\u2212";

export function debtKpis(s: DebtState): Tile[] {
  const owned = s.owned;
  const owed = owned.reduce((n, d) => n + d.balanceMinor, 0);
  const paid = owned.reduce((n, d) => n + d.paidOffMinor, 0);
  const orig = owned.reduce((n, d) => n + d.originalMinor, 0);
  const cleared = owned.filter((d) => d.isPaidOff).length;
  const pct = orig > 0 ? Math.round(Math.min(paid / orig, 1) * 100) : null;

  return [
    {
      label: "Total owed",
      value: formatMoney(owed),
      meta: `${owned.length} ${plural(owned.length, "debt", "debts")} you own`,
      tone: owed > 0 ? "down" : "up",
    },
    { label: "Paid off", value: formatMoney(paid), meta: "since you started", tone: "up" },
    {
      label: "Payoff progress",
      value: pct === null ? "—" : `${pct}%`,
      meta: pct === null ? "no debts yet" : `of ${formatMoney(orig)} original`,
      tone: pct !== null && pct >= 100 ? "up" : null,
    },
    {
      label: "Cleared",
      value: String(cleared),
      meta: cleared === 1 ? "debt fully paid" : "debts fully paid",
      tone: cleared > 0 ? "up" : null,
    },
  ];
}

export const MILESTONE_LABEL: Partial<Record<DebtMilestone, string>> = {
  Quarter: "Great start!",
  Half: "Halfway there!",
  ThreeQuarter: "Almost there!",
  Complete: "Debt free!",
};

export interface DebtView {
  pct: number;
  fillPct: number;
  badge: string | null;
  balanceText: string;
  originalText: string;
  eta: { month: string } | { none: true } | null;
}

export function debtView(d: Debt): DebtView {
  const pct = d.progress === null ? 0 : Math.round(d.progress * 100);
  const fillPct = d.progress === null ? 0 : Math.min(d.progress * 100, 100);

  let eta: DebtView["eta"] = null;
  if (!d.isPaidOff) {
    if (d.estimatedPayoffDate) {
      const when = parseLocalDate(d.estimatedPayoffDate);
      eta = { month: `${monthName(when.getMonth() + 1)} ${when.getFullYear()}` };
    } else {
      eta = { none: true };
    }
  }

  return {
    pct,
    fillPct,
    badge: MILESTONE_LABEL[d.milestone] ?? null,
    balanceText: formatMoney(d.balanceMinor),
    originalText: `of ${formatMoney(d.originalMinor)} original`,
    eta,
  };
}

export const RING_C = 213.6;

export function ringOffset(fillPct: number): string {
  return (RING_C * (1 - fillPct / 100)).toFixed(1);
}

export function paymentRow(p: DebtPayment): HistoryRow {
  const raised = p.amountMinor < 0;
  return {
    id: p.id,
    dateText: formatShortDate(p.date),
    label: SOURCE_LABEL[p.source],
    note: p.note,
    amountText: (raised ? "+" : MINUS) + formatMoney(Math.abs(p.amountMinor)),
    tone: raised ? "neg" : "pos",
    editable: p.source === "Manual",
  };
}

export function editPaymentAvailableMinor(d: Debt, p: DebtPayment): number {
  return d.balanceMinor + p.amountMinor;
}

export function archiveDebtMessage(name: string): string {
  return `Archive “${name}”? It’s hidden from your list; payment history is kept and you can restore it.`;
}
