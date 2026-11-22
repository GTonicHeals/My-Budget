import type { BudgetOwner } from "../../api/types";

export function ledgerLabel(o: BudgetOwner): string {
  if (o.isSelf) return "My ledger";
  return o.canEdit ? `${o.label} · joint` : `${o.label} · view only`;
}

export function resolveLedgerOwner(owners: BudgetOwner[], requested: string | null): BudgetOwner | undefined {
  return owners.find((o) => o.ownerId === requested) ?? owners.find((o) => o.isSelf);
}

/** Which budget a new/edited transaction lands in. null = Mine. */
export function defaultTarget(o: {
  editing: boolean;
  ledger: BudgetOwner | undefined;
  jointBudgets: BudgetOwner[];
  defaultTxnOwnerId: string | null;
}): string | null {
  if (o.ledger && !o.ledger.isSelf && (o.editing || o.ledger.canEdit)) return o.ledger.ownerId;
  if (o.editing) return null;
  return o.jointBudgets.some((j) => j.ownerId === o.defaultTxnOwnerId) ? o.defaultTxnOwnerId : null;
}
