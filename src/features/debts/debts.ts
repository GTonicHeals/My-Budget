import type { Debt, DebtPayment, DebtState } from "../../api/types";
import { formatShortDate, monthName, parseLocalDate } from "../../ui/dates";
import { formatMoney } from "../../ui/format";
import type { HistoryRow } from "../../ui/HistoryList";
import type { StatItem } from "../../ui/Stat";
import { SOURCE_LABEL } from "../goals/goals";

const MINUS = "\u2212";

export function debtStats(s: DebtState): StatItem[] {
  const owed = s.owned.reduce((n, d) => n + d.balanceMinor, 0);
  const paid = s.owned.reduce((n, d) => n + d.paidOffMinor, 0);
  const orig = s.owned.reduce((n, d) => n + d.originalMinor, 0);
  const pct = orig > 0 ? Math.round(Math.min(paid / orig, 1) * 100) : null;
  return [
    { label: "Owed", value: formatMoney(owed, { cents: "auto" }) },
    { label: "Paid off", value: formatMoney(paid, { cents: "auto" }) },
    { label: "Progress", value: pct === null ? "—" : `${pct}%` },
  ];
}

export interface DebtView {
  pct: number;
  fillPct: number;
  balanceText: string;
  paidText: string;
  eta: string | null;
}

export function debtView(d: Debt): DebtView {
  const pct = d.progress === null ? 0 : Math.round(d.progress * 100);
  const fillPct = d.progress === null ? 0 : Math.min(d.progress * 100, 100);

  let eta: string | null = null;
  if (!d.isPaidOff && d.estimatedPayoffDate) {
    const when = parseLocalDate(d.estimatedPayoffDate);
    eta = `${monthName(when.getMonth() + 1)} ${when.getFullYear()}`;
  }

  return {
    pct,
    fillPct,
    balanceText: formatMoney(d.balanceMinor),
    paidText: `${formatMoney(d.paidOffMinor)} of ${formatMoney(d.originalMinor)}`,
    eta,
  };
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
