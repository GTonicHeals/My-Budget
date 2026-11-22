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

export interface BudgetReportRow {
  categoryId: number;
  categoryName: string;
  colorHex: string | null;
  spentMinor: number;
  templateLimitMinor: number | null;
  limitMinor: number | null;
  carryOverMinor: number;
  carryOverEnabled: boolean;
  defaultBudgetMinor: number;
  isFromDefault: boolean;
  showWeekly: boolean;
  weekSpentMinor: number;
  perWeekMinor: number | null;
  weekAllowanceMinor: number | null;
  aheadOfPace: boolean | null;
  weekStartLeftMinor: number | null;
  weekStartDaysLeft: number | null;
}

export interface BudgetReport {
  year: number;
  month: number;
  canEdit: boolean;
  rows: BudgetReportRow[];
}

export interface NextMonthLock {
  year: number;
  month: number;
  monthLabel: string;
  locked: boolean;
  autoLockEnabled: boolean;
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

export interface SpendSummary {
  incomeMinor: number;
  spentMinor: number;
  netMinor: number;
  savingsRatePct: number;
  avgMonthlySpendMinor: number | null;
  avgMonths: number;
}

export type PaceStatus = "Over" | "AtLimit" | "AtRisk" | "OnTrack";

export interface CategoryPace {
  categoryId: number;
  name: string;
  colorHex: string | null;
  spentMinor: number;
  budgetMinor: number;
  projectedMinor: number;
  status: PaceStatus;
}

export interface MonthPace {
  dayOfMonth: number;
  daysInMonth: number;
  spentMinor: number;
  projectedMinor: number;
  budgetedMinor: number;
  usualMinor: number | null;
  categories: CategoryPace[];
}

export interface MerchantSpend {
  name: string;
  totalMinor: number;
  count: number;
  avgMinor: number;
  topCategory: string;
}

export type InsightSeverity = "Alert" | "Warning" | "Info" | "Good";

export interface SpendingInsight {
  kind: string;
  severity: InsightSeverity;
  title: string;
  detail: string;
  amountMinor: number;
  categoryId: number | null;
}

export interface ReportSubscription {
  name: string;
  monthlyCostMinor: number;
  frequencyLabel: string;
}

export interface ReportHabit {
  description: string;
  occurrences: number;
  monthlyCostMinor: number;
  annualCostMinor: number;
}

export interface SpendingAnalysis {
  months: number;
  asOf: string;
  summary: SpendSummary;
  trend: ReportTrendPoint[];
  pace: MonthPace;
  categories: CategorySpend[];
  merchants: MerchantSpend[];
  weekdayAvgMinor: number[];
  insights: SpendingInsight[];
  subscriptions: ReportSubscription[];
  monthlyDripMinor: number;
  habits: ReportHabit[];
  monthlyHabitsMinor: number;
  baselineReady: boolean;
}

export type CategoryKind = "Expense" | "Income";
export type TransactionType = "Standard" | "Transfer";

export interface Category {
  id: number;
  name: string;
  kind: CategoryKind;
  group: BudgetGroup;
  colorHex: string | null;
  icon: string | null;
}

export interface CategoryAdmin extends Category {
  isArchived: boolean;
  showWeekly: boolean;
}

export interface CreateCategoryInput {
  name: string;
  kind: CategoryKind;
  group: BudgetGroup;
  colorHex: string;
  showWeekly: boolean;
}

export interface UpdateCategoryInput {
  name: string;
  colorHex: string;
  showWeekly: boolean;
}

export interface TransactionRow {
  id: number;
  amountMinor: number;
  categoryId: number;
  categoryName: string;
  kind: CategoryKind;
  /** yyyy-MM-dd */
  date: string;
  description: string | null;
  merchant: string | null;
  type: TransactionType;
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

export interface TransactionInput {
  /** Dollars. */
  amount: number;
  categoryId: number;
  /** yyyy-MM-dd */
  date: string;
  description: string | null;
  merchant: string | null;
  ownerId: string | null;
}

export type RecurrenceFrequency = "Weekly" | "BiWeekly" | "Monthly" | "Annually";

export interface RecurringItem {
  id: number;
  categoryId: number;
  categoryName: string;
  kind: CategoryKind;
  amountMinor: number;
  frequency: RecurrenceFrequency;
  startDate: string;
  nextDueDate: string;
  isActive: boolean;
  description: string | null;
  savingsAccountId: number | null;
  savingsAccountName: string | null;
  savingsAllocationAmountMinor: number | null;
  savingsAllocationPercentage: number | null;
  debtId: number | null;
  debtName: string | null;
  debtAllocationAmountMinor: number | null;
}

export interface RecurringSavingsOption {
  id: number;
  name: string;
}

export interface RecurringDebtOption {
  id: number;
  name: string;
  balanceMinor: number;
}

export interface RecurringState {
  items: RecurringItem[];
  savingsOptions: RecurringSavingsOption[];
  debtOptions: RecurringDebtOption[];
}

export interface SaveRecurringInput {
  categoryId: number;
  /** Dollars. */
  amount: number;
  frequency: RecurrenceFrequency;
  startDate: string;
  description: string | null;
  savingsAccountId: number | null;
  savingsAllocationAmount: number | null;
  savingsAllocationPercentage: number | null;
  debtId: number | null;
  debtAllocationAmount: number | null;
}
