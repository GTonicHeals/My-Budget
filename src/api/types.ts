export type ThemeChoice = "PokeDaylight" | "PokeMidnight" | "BudgetLight" | "BudgetDark";

export interface BudgetOwner {
  ownerId: string;
  label: string;
  isSelf: boolean;
  canEdit: boolean;
}

export interface SettingsState {
  displayName: string | null;
  email: string | null;
  version: string;
  defaultBudgetOwnerId: string | null;
  owners: BudgetOwner[];
  theme: ThemeChoice;
  autoLockNextMonth: boolean;
  defaultTransactionBudgetOwnerId: string | null;
  jointBudgets: BudgetOwner[] | null;
}
