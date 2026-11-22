import type { RecurrenceFrequency, RecurringItem } from "../../../api/types";
import { formatMoney } from "../../../ui/format";

export const FREQ_LABEL: Record<RecurrenceFrequency, string> = {
  Weekly: "Weekly",
  BiWeekly: "Bi-weekly",
  Monthly: "Monthly",
  Annually: "Annually",
};

/** Monthly cash impact in minor units; mirrors the server's NormaliseToMonthlyMinor. */
export function monthlyMinor(amountMinor: number, freq: RecurrenceFrequency): number {
  switch (freq) {
    case "Weekly":
      return Math.round((amountMinor * 52) / 12);
    case "BiWeekly":
      return Math.round((amountMinor * 26) / 12);
    case "Annually":
      return Math.round(amountMinor / 12);
    default:
      return amountMinor;
  }
}

/** Whole days from `today` (local) to the ISO date; null when more than two weeks out. */
export function relativeDue(iso: string, today: Date): string | null {
  const [y, m, d] = iso.split("-").map(Number);
  const due = Date.UTC(y, m - 1, d);
  const now = Date.UTC(today.getFullYear(), today.getMonth(), today.getDate());
  const days = Math.round((due - now) / 86_400_000);
  if (days < 0) return "overdue";
  if (days === 0) return "today";
  if (days === 1) return "tomorrow";
  if (days <= 14) return `in ${days} days`;
  return null;
}

export function allocLabel(item: RecurringItem): string | null {
  if (item.savingsAllocationAmountMinor != null) return formatMoney(item.savingsAllocationAmountMinor);
  if (item.savingsAllocationPercentage != null) return `${item.savingsAllocationPercentage}%`;
  return null;
}

export function recurringKpis(items: RecurringItem[]): {
  inflowMinor: number;
  outflowMinor: number;
  activeCount: number;
  nextDue: string | null;
} {
  let inflowMinor = 0;
  let outflowMinor = 0;
  let activeCount = 0;
  let nextDue: string | null = null;
  for (const it of items) {
    if (!it.isActive) continue;
    activeCount++;
    const monthly = monthlyMinor(it.amountMinor, it.frequency);
    if (it.kind === "Income") inflowMinor += monthly;
    else outflowMinor += monthly;
    if (nextDue === null || it.nextDueDate < nextDue) nextDue = it.nextDueDate;
  }
  return { inflowMinor, outflowMinor, activeCount, nextDue };
}
