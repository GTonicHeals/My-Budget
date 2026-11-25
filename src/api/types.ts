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
  joint: SettingsJoint | null;
}

/** The caller's Active joint budget; names only. */
export interface SettingsJoint {
  status: "Active";
  ledgerIsMine: boolean;
  partnerName: string;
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

// ---- Goals (savings), debts and accounts ----

export interface SavingsAccount {
  id: number;
  name: string;
  balanceMinor: number;
  targetMinor: number | null;
  progress: number | null;
  remainingMinor: number | null;
  isOwned: boolean;
  isArchived: boolean;
  currency: string;
}

export interface TransferDestination {
  id: number;
  name: string;
  isOwned: boolean;
  ownerDisplayName: string | null;
}

export type ContributionSource =
  | "Manual"
  | "Paycheck"
  | "Transfer"
  | "IncomeAllocation"
  | "Spend"
  | "Reconciliation";

export interface SavingsContribution {
  id: number;
  amountMinor: number;
  date: string;
  source: ContributionSource;
  note: string | null;
}

export interface SavingsState {
  accounts: SavingsAccount[];
  archived: SavingsAccount[];
  checkingMinor: number;
  destinations: TransferDestination[];
}

export interface GoalInput {
  name: string;
  /** Dollars. */
  target: number | null;
}

export interface AdjustGoalInput {
  /** Dollars. */
  amount: number;
  date: string;
  isWithdrawal: boolean;
  note: string | null;
}

export interface TransferInput {
  sourceKind: "Checking" | "Savings";
  fromAccountId: number;
  toAccountId: number;
  /** Dollars. */
  amount: number;
  memo: string | null;
}

export type DebtMilestone = "None" | "Quarter" | "Half" | "ThreeQuarter" | "Complete";

export interface Debt {
  id: number;
  name: string;
  balanceMinor: number;
  originalMinor: number;
  paidOffMinor: number;
  progress: number | null;
  isPaidOff: boolean;
  milestone: DebtMilestone;
  estimatedPayoffDate: string | null;
  isOwned: boolean;
  isArchived: boolean;
  currency: string;
}

export type PaymentSource = "Manual" | "Paycheck" | "Reconciliation";

export interface DebtPayment {
  id: number;
  amountMinor: number;
  date: string;
  source: PaymentSource;
  note: string | null;
}

export interface DebtState {
  owned: Debt[];
  shared: Debt[];
  archived: Debt[];
}

export interface DebtInput {
  name: string;
  /** Dollars. */
  originalPrincipal: number;
  /** Dollars; null keeps the default. */
  currentBalance: number | null;
}

export interface PaymentInput {
  /** Dollars. */
  amount: number;
  date: string;
  note: string | null;
}

export interface AccountsState {
  checkingMinor: number;
  lifetimeIncomeMinor: number;
  lifetimeExpenseMinor: number;
  netToSavingsMinor: number;
  savingsTotalMinor: number;
  totalAssetsMinor: number;
  debtTotalMinor: number;
  netWorthMinor: number;
  owned: SavingsAccount[];
  shared: SavingsAccount[];
}

export interface ReconcileInput {
  /** Dollars; checking may be negative. */
  actualBalance: number;
  date: string;
}

export interface VaultEntry {
  id: number;
  provider: string;
  label: string;
  accountNumber: string;
  contractNumber: string | null;
  notes: string | null;
  updatedAt: string;
  locked: boolean;
}

export interface VaultInput {
  provider: string;
  label: string;
  accountNumber: string;
  contractNumber: string | null;
  notes: string | null;
}

export type ShareRole = "Viewer" | "Editor" | "Owner";
export type ResourceType = "SavingsAccount" | "Budget" | "Debt";

export interface FamilySharedSavings {
  savingsAccountId: number;
  name: string;
  role: ShareRole;
}

export interface FamilySharedDebt {
  debtId: number;
  name: string;
}

export interface FamilyMember {
  memberUserId: string;
  memberDisplay: string;
  budgetRole: ShareRole | null;
  sharedSavings: FamilySharedSavings[];
  sharedDebts: FamilySharedDebt[];
  memberSince: string;
}

export interface FamilyPendingInvite {
  invitationId: string;
  inviteeEmail: string;
  resourceType: ResourceType;
  expiresAt: string;
}

export interface FamilyResource {
  resourceId: number;
  name: string;
}

export interface FamilyState {
  members: FamilyMember[];
  pending: FamilyPendingInvite[];
  ownedSavings: FamilyResource[];
  ownedDebts: FamilyResource[];
  joint: FamilyJoint | null;
  jointCandidates: JointCandidate[] | null;
}

export type JointStatus = "Proposed" | "Active";

export interface FamilyJoint {
  id: number;
  status: JointStatus;
  ledgerIsMine: boolean;
  partnerName: string;
  proposedByMe: boolean;
  personalRecurringCount: number;
  personalTransactionCountThisMonth: number;
}

export interface JointCandidate {
  userId: string;
  name: string;
}

export interface NotificationItem {
  id: number;
  kind: string;
  text: string;
  createdAt: string;
  read: boolean;
}

export interface NotificationFeed {
  unread: number;
  items: NotificationItem[];
}

/** Invite and grant responses echo the server status name. */
export interface StatusResponse {
  status: string;
}

export type ChangeKind = "Added" | "Changed" | "Fixed" | "Removed";

export interface ChangelogItem {
  kind: ChangeKind;
  headline: string;
  detail: string | null;
  finance: boolean;
}

export interface ChangelogHighlight {
  icon: string;
  title: string;
  line: string;
}

export interface ChangelogRelease {
  version: string;
  date: string | null;
  isUnreleased: boolean;
  changes: ChangelogItem[];
  /** The Budget app's own version when this release ships /money changes. */
  moneyVersion: string | null;
  highlights: ChangelogHighlight[];
}

export interface ChangelogResponse {
  currentVersion: string;
  currentMoneyVersion: string | null;
  releases: ChangelogRelease[];
}

/** Launch-card state: the current Budget version (null = nothing to show) and whether this account dismissed it. */
export interface MoneyWhatsNew {
  currentVersion: string | null;
  seen: boolean;
}

export type BugSeverity = "Low" | "Medium" | "High";
export type BugStatus = "Open" | "Triaged" | "InProgress" | "Fixed" | "WontFix";

export interface BugReport {
  id: number;
  title: string;
  description: string;
  severity: BugSeverity;
  status: BugStatus;
  page: string | null;
  appVersion: string | null;
  createdAt: string;
}

export interface BugReportInput {
  title: string;
  description: string;
  severity: BugSeverity;
  page: string | null;
}

export type CarryMode = "Fresh" | "Pick" | "Range";
export type CarryTreatment = "Count" | "Ignore";
export interface YearMonth {
  year: number;
  month: number;
}
export interface CarryHistoryMonth extends YearMonth {
  budgetMinor: number | null;
  spentMinor: number;
  leftoverMinor: number;
  hasBudget: boolean;
  carryOn: boolean;
}
export interface CarryPick extends YearMonth {
  treatment: CarryTreatment;
}
export interface CarryPrefill {
  mode: CarryMode;
  start: YearMonth;
  keepStart: boolean;
  rangeFrom: YearMonth | null;
  rangeTo: YearMonth | null;
  picks: CarryPick[];
  pickFacts: CarryHistoryMonth[];
  autoMonths: CarryHistoryMonth[];
}
export interface CarryHistory {
  months: CarryHistoryMonth[];
  hasOlder: boolean;
  prefill: CarryPrefill;
}
export interface SaveCarryPlanInput {
  categoryId: number;
  year: number;
  month: number;
  mode: CarryMode;
  rangeFrom: YearMonth | null;
  rangeTo: YearMonth | null;
  months: CarryPick[];
  limitDollars: number;
  keepStart: boolean;
  ownerId: string | null;
}
