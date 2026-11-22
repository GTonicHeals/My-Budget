import type { VaultEntry } from "../../api/types";
import { formatMediumDate, isoDate } from "../../ui/dates";

export const NOTES_MASK = "••••••";

/** "•••• 6789" — last four characters only; "" for an empty value. */
export function maskValue(v: string): string {
  if (!v) return "";
  return "•••• " + (v.length <= 4 ? v : v.slice(-4));
}

/** "Updated Nov 3, 2026" in the local calendar. */
export function updatedText(iso: string): string {
  return "Updated " + formatMediumDate(isoDate(new Date(iso)));
}

/** Case-insensitive search over label and provider; a blank query returns all. */
export function filterVault(entries: VaultEntry[], q: string): VaultEntry[] {
  const needle = q.trim().toLowerCase();
  if (!needle) return entries;
  return entries.filter((e) => `${e.label} ${e.provider}`.toLowerCase().includes(needle));
}

export function deleteVaultMessage(e: VaultEntry): string {
  return `Delete "${e.label}" (${e.provider})? This cannot be undone.`;
}

export type VaultField = "accountNumber" | "contractNumber" | "notes";

export const FIELD_LABEL: Record<VaultField, string> = {
  accountNumber: "Account #",
  contractNumber: "Contract #",
  notes: "Notes",
};

/** Account # always; Contract # and Notes only when set. */
export function visibleFields(e: VaultEntry): VaultField[] {
  const fields: VaultField[] = ["accountNumber"];
  if (e.contractNumber) fields.push("contractNumber");
  if (e.notes) fields.push("notes");
  return fields;
}
