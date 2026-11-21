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

export type BudgetGroup = "Essentials" | "Lifestyle" | "Goals";
export type BudgetStatus = "None" | "Good" | "Warn" | "Over" | "Unbudgeted";

export interface BudgetMonthRow {
  categoryId: number;
  name: string;
  group: BudgetGroup;
  colorHex: string | null;
  templateMinor: number;
  carryOverEnabled: boolean;
  carryOverMinor: number;
  isFromDefault: boolean;
  spentMinor: number;
  hasBudget: boolean;
  budgetMinor: number;
  leftMinor: number;
  status: BudgetStatus;
}

export interface BudgetMonthGroup {
  group: BudgetGroup;
  categories: BudgetMonthRow[];
  budgetMinor: number;
  spentMinor: number;
}

export interface BudgetMonth {
  year: number;
  month: number;
  incomeMinor: number;
  upcomingIncomeMinor: number;
  groups: BudgetMonthGroup[];
  budgetedMinor: number;
  spentMinor: number;
  unbudgetedSpentMinor: number;
  leftToSpendMinor: number;
  netMinor: number;
  isFullyBudgeted: boolean;
  noneOver: boolean;
}

export interface UpcomingBill {
  name: string;
  category: string;
  /** yyyy-MM-dd */
  date: string;
  amountMinor: number;
}

export interface CategorySpend {
  categoryId: number;
  name: string;
  colorHex: string | null;
  group: string;
  totalMinor: number;
  sharePct: number;
  monthlyMinor: number[];
  lastMonthMinor: number;
  baselineMinor: number;
  changePct: number | null;
}

export interface ReportTrendPoint {
  year: number;
  month: number;
  label: string;
  incomeMinor: number;
  expenseMinor: number;
}

export interface SpendingAnalysis {
  months: number;
  asOf: string;
  trend: ReportTrendPoint[];
  categories: CategorySpend[];
  // Other server fields (summary, pace, merchants, insights, ...) are typed when the Analyze plan uses them.
  [other: string]: unknown;
}

export interface TransactionRow {
  id: number;
  amountMinor: number;
  categoryId: number;
  categoryName: string;
  kind: "Expense" | "Income";
  /** yyyy-MM-dd */
  date: string;
  description: string | null;
  merchant: string | null;
  type: string;
  /** Who logged it, when viewing a shared ledger. */
  loggedBy: string | null;
}

export interface TransactionPage {
  items: TransactionRow[];
  totalItems: number;
  page: number;
  pageSize: number;
  canEdit: boolean;
}
