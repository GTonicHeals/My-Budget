import type {
  AccountsState,
  BudgetMonth,
  BudgetMonthGroup,
  BudgetMonthRow,
  BudgetOwner,
  BudgetReport,
  BudgetReportRow,
  Category,
  CategoryAdmin,
  CategorySpend,
  Debt,
  DebtPayment,
  DebtState,
  NextMonthLock,
  RecurringState,
  SavingsAccount,
  SavingsContribution,
  SavingsState,
  SettingsState,
  SpendingAnalysis,
  TransactionPage,
  TransactionRow,
  UpcomingBill,
} from "../api/types";

type RowInput = Pick<BudgetMonthRow, "categoryId" | "name" | "group" | "templateMinor" | "spentMinor"> &
  Partial<BudgetMonthRow>;

function row(r: RowInput): BudgetMonthRow {
  const carryOverMinor = r.carryOverMinor ?? 0;
  const hasBudget = r.templateMinor > 0;
  const budgetMinor = hasBudget ? Math.max(0, r.templateMinor + carryOverMinor) : 0;
  const status: BudgetMonthRow["status"] = !hasBudget
    ? r.spentMinor > 0
      ? "Unbudgeted"
      : "None"
    : r.spentMinor > budgetMinor
      ? "Over"
      : r.spentMinor / budgetMinor >= 0.8
        ? "Warn"
        : "Good";
  return {
    colorHex: null,
    carryOverEnabled: false,
    carryOverMinor,
    isFromDefault: false,
    hasBudget,
    budgetMinor,
    leftMinor: budgetMinor - r.spentMinor,
    status,
    ...r,
  };
}

function group(g: BudgetMonthGroup["group"], categories: BudgetMonthRow[]): BudgetMonthGroup {
  return {
    group: g,
    categories,
    budgetMinor: categories.reduce((s, c) => s + c.budgetMinor, 0),
    spentMinor: categories.reduce((s, c) => s + c.spentMinor, 0),
  };
}

/** November 2026: Good (Groceries), Warn (Transport, from default), Over (Dining, negative carry-over), Unbudgeted (Clothing). */
export function monthFixture(): BudgetMonth {
  const groups = [
    group("Essentials", [
      row({ categoryId: 1, name: "Rent", group: "Essentials", templateMinor: 150000, spentMinor: 150000 }),
      row({ categoryId: 3, name: "Groceries", group: "Essentials", templateMinor: 60000, spentMinor: 41200 }),
      row({
        categoryId: 4,
        name: "Transport",
        group: "Essentials",
        templateMinor: 20000,
        spentMinor: 17500,
        isFromDefault: true,
      }),
    ]),
    group("Lifestyle", [
      row({
        categoryId: 5,
        name: "Dining",
        group: "Lifestyle",
        templateMinor: 25000,
        spentMinor: 29000,
        carryOverEnabled: true,
        carryOverMinor: -3000,
      }),
      row({ categoryId: 6, name: "Entertainment", group: "Lifestyle", templateMinor: 10000, spentMinor: 4500 }),
      row({ categoryId: 7, name: "Clothing", group: "Lifestyle", templateMinor: 0, spentMinor: 6200 }),
    ]),
    group("Goals", [
      row({ categoryId: 8, name: "Emergency fund", group: "Goals", templateMinor: 30000, spentMinor: 0 }),
    ]),
  ];
  const all = groups.flatMap((g) => g.categories);
  const budgetedMinor = groups.reduce((s, g) => s + g.budgetMinor, 0);
  const spentMinor = groups.reduce((s, g) => s + g.spentMinor, 0);
  const incomeMinor = 420000;
  return {
    year: 2026,
    month: 11,
    incomeMinor,
    upcomingIncomeMinor: 0,
    groups,
    budgetedMinor,
    spentMinor,
    unbudgetedSpentMinor: all.filter((c) => !c.hasBudget).reduce((s, c) => s + c.spentMinor, 0),
    leftToSpendMinor: budgetedMinor - spentMinor,
    netMinor: incomeMinor - spentMinor,
    isFullyBudgeted: false,
    noneOver: false,
  };
}

export function emptyMonthFixture(): BudgetMonth {
  return {
    year: 2026,
    month: 11,
    incomeMinor: 0,
    upcomingIncomeMinor: 0,
    groups: [],
    budgetedMinor: 0,
    spentMinor: 0,
    unbudgetedSpentMinor: 0,
    leftToSpendMinor: 0,
    netMinor: 0,
    isFullyBudgeted: false,
    noneOver: false,
  };
}

const MONTH_LABELS = ["Jan", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec"];

// Nov 2026 values; they total 138400. Earlier months are derived deterministically from them.
const NOV: Array<{ id: number; name: string; group: string; nov: number }> = [
  { id: 3, name: "Groceries", group: "Essentials", nov: 41200 },
  { id: 5, name: "Dining", group: "Lifestyle", nov: 29000 },
  { id: 4, name: "Transport", group: "Essentials", nov: 17500 },
  { id: 10, name: "Utilities", group: "Essentials", nov: 14000 },
  { id: 7, name: "Clothing", group: "Lifestyle", nov: 15200 },
  { id: 11, name: "Health", group: "Essentials", nov: 12000 },
  { id: 6, name: "Entertainment", group: "Lifestyle", nov: 9500 },
];

/** Months back from Nov 2026, oldest first: for 6 months this is Jun..Nov. */
function windowMonths(months: number) {
  return Array.from({ length: months }, (_, i) => {
    const back = months - 1 - i;
    const idx = 10 - back; // Nov = index 10
    const year = idx < 0 ? 2025 : 2026;
    const month = ((idx % 12) + 12) % 12;
    return { year, month: month + 1, label: MONTH_LABELS[month], back };
  });
}

const CHANGE: Record<number, { baselineMinor: number; changePct: number }> = {
  3: { baselineMinor: 40000, changePct: 9 },
  5: { baselineMinor: 22000, changePct: 20 },
  4: { baselineMinor: 23875, changePct: -20 },
};

export function reportsFixture(months: number): SpendingAnalysis {
  const win = windowMonths(months);
  const categories: CategorySpend[] = NOV.map((c) => {
    // Deterministic wobble of +/-10% by months-back; Nov (back = 0) is exact.
    const monthlyMinor = win.map((m) =>
      m.back === 0 ? c.nov : Math.round((c.nov * (100 + ((m.back * 7 + c.id * 3) % 21) - 10)) / 100 / 100) * 100,
    );
    return {
      categoryId: c.id,
      name: c.name,
      colorHex: null,
      group: c.group,
      totalMinor: monthlyMinor.reduce((s, v) => s + v, 0),
      sharePct: 0,
      monthlyMinor,
      lastMonthMinor: monthlyMinor[monthlyMinor.length - 2] ?? 0,
      baselineMinor: CHANGE[c.id]?.baselineMinor ?? 0,
      changePct: CHANGE[c.id]?.changePct ?? null,
    };
  });
  const grand = categories.reduce((s, c) => s + c.totalMinor, 0);
  for (const c of categories) c.sharePct = Math.round((c.totalMinor / grand) * 100);
  const trend = win.map((m, i) => ({
    year: m.year,
    month: m.month,
    label: m.label,
    incomeMinor: 420000,
    expenseMinor: categories.reduce((s, c) => s + c.monthlyMinor[i], 0),
  }));
  const incomeMinor = 420000 * months;
  const spentMinor = trend.reduce((s, t) => s + t.expenseMinor, 0);
  const netMinor = incomeMinor - spentMinor;
  const prior = trend.slice(0, -1);
  return {
    months,
    asOf: "2026-11-21",
    summary: {
      incomeMinor,
      spentMinor,
      netMinor,
      savingsRatePct: Math.round((netMinor / incomeMinor) * 100),
      avgMonthlySpendMinor: prior.length
        ? Math.round(prior.reduce((s, t) => s + t.expenseMinor, 0) / prior.length)
        : null,
      avgMonths: months - 1,
    },
    trend,
    pace: {
      dayOfMonth: 21,
      daysInMonth: 30,
      spentMinor: 138400,
      projectedMinor: 171000,
      budgetedMinor: 160000,
      usualMinor: 137500,
      categories: [
        { categoryId: 3, name: "Groceries", colorHex: "#2a78d6", spentMinor: 41200, budgetMinor: 60000, projectedMinor: 58000, status: "OnTrack" },
        { categoryId: 5, name: "Dining", colorHex: "#eb6834", spentMinor: 29000, budgetMinor: 25000, projectedMinor: 39000, status: "Over" },
        { categoryId: 4, name: "Transport", colorHex: null, spentMinor: 17500, budgetMinor: 20000, projectedMinor: 24000, status: "AtRisk" },
        { categoryId: 7, name: "Clothing", colorHex: null, spentMinor: 15200, budgetMinor: 15200, projectedMinor: 18000, status: "AtLimit" },
      ],
    },
    categories,
    merchants: [
      { name: "Fresh Market", totalMinor: 98000, count: 14, avgMinor: 7000, topCategory: "Groceries" },
      { name: "Metro Transit", totalMinor: 42000, count: 12, avgMinor: 3500, topCategory: "Transport" },
      { name: "Corner Bistro", totalMinor: 36500, count: 5, avgMinor: 7300, topCategory: "Dining" },
    ],
    weekdayAvgMinor: [3200, 2800, 3000, 3500, 5200, 7400, 4100],
    insights: [
      {
        kind: "CategorySpike",
        severity: "Alert",
        title: "Dining is running hot",
        detail: "You've spent $290.00 on Dining, 20% above your usual.",
        amountMinor: 29000,
        categoryId: 5,
      },
      {
        kind: "SavingsRate",
        severity: "Good",
        title: "Strong savings rate",
        detail: "You kept 67% of your income over the last 6 months.",
        amountMinor: 0,
        categoryId: null,
      },
    ],
    subscriptions: [
      { name: "Streaming", monthlyCostMinor: 1699, frequencyLabel: "Monthly" },
      { name: "Phone plan", monthlyCostMinor: 5500, frequencyLabel: "Monthly" },
      { name: "Car insurance", monthlyCostMinor: 12000, frequencyLabel: "Yearly" },
    ],
    monthlyDripMinor: 19199,
    habits: [{ description: "Coffee", occurrences: 18, monthlyCostMinor: 3600, annualCostMinor: 43200 }],
    monthlyHabitsMinor: 3600,
    baselineReady: true,
  };
}

export function emptyReportsFixture(): SpendingAnalysis {
  return {
    months: 6,
    asOf: "2026-11-21",
    summary: { incomeMinor: 0, spentMinor: 0, netMinor: 0, savingsRatePct: 0, avgMonthlySpendMinor: null, avgMonths: 0 },
    trend: [],
    pace: { dayOfMonth: 21, daysInMonth: 30, spentMinor: 0, projectedMinor: 0, budgetedMinor: 0, usualMinor: null, categories: [] },
    categories: [],
    merchants: [],
    weekdayAvgMinor: [0, 0, 0, 0, 0, 0, 0],
    insights: [],
    subscriptions: [],
    monthlyDripMinor: 0,
    habits: [],
    monthlyHabitsMinor: 0,
    baselineReady: false,
  };
}

export function youngReportsFixture(): SpendingAnalysis {
  const r = reportsFixture(3);
  return {
    ...r,
    summary: { ...r.summary, avgMonthlySpendMinor: null, avgMonths: 2 },
    pace: { ...r.pace, usualMinor: null },
    baselineReady: false,
    categories: r.categories.map((c) => ({ ...c, baselineMinor: 0, changePct: null })),
  };
}

export function billsFixture(): UpcomingBill[] {
  return [
    { name: "Internet", category: "Utilities", date: "2026-11-25", amountMinor: 6000 },
    { name: "Streaming", category: "Subscriptions", date: "2026-11-28", amountMinor: 1599 },
    { name: "Rent", category: "Rent", date: "2026-12-01", amountMinor: 150000 },
  ];
}

export const SELF_OWNER: BudgetOwner = { ownerId: "u1", label: "You", isSelf: true, canEdit: true };
export const OTHER_OWNER: BudgetOwner = { ownerId: "u2", label: "Sam", isSelf: false, canEdit: false };

export const JOINT_OWNER: BudgetOwner = { ownerId: "u3", label: "Jo", isSelf: false, canEdit: true };

export function settingsFixture({
  owners = [SELF_OWNER],
  jointBudgets = null,
  defaultTransactionBudgetOwnerId = null,
}: {
  owners?: BudgetOwner[];
  jointBudgets?: BudgetOwner[] | null;
  defaultTransactionBudgetOwnerId?: string | null;
} = {}): SettingsState {
  return {
    displayName: "Alex",
    email: "alex@example.test",
    version: "test",
    defaultBudgetOwnerId: null,
    owners,
    theme: "BudgetLight",
    autoLockNextMonth: false,
    defaultTransactionBudgetOwnerId,
    jointBudgets,
  };
}

export function categoriesFixture(): Category[] {
  return [
    { id: 3, name: "Groceries", kind: "Expense", group: "Essentials", colorHex: "#2a78d6", icon: null },
    { id: 4, name: "Transport", kind: "Expense", group: "Essentials", colorHex: null, icon: null },
    { id: 5, name: "Dining", kind: "Expense", group: "Lifestyle", colorHex: null, icon: null },
    { id: 10, name: "Salary", kind: "Income", group: "Essentials", colorHex: null, icon: null },
    { id: 11, name: "Internet", kind: "Expense", group: "Essentials", colorHex: null, icon: null },
    { id: 12, name: "Streaming", kind: "Expense", group: "Lifestyle", colorHex: null, icon: null },
    { id: 13, name: "Car payment", kind: "Expense", group: "Essentials", colorHex: null, icon: null },
  ];
}

type ReportRowInput = Pick<BudgetReportRow, "categoryId" | "categoryName" | "spentMinor"> & Partial<BudgetReportRow>;

function reportRow(r: ReportRowInput): BudgetReportRow {
  return {
    colorHex: null,
    templateLimitMinor: null,
    limitMinor: null,
    carryOverMinor: 0,
    carryOverEnabled: false,
    defaultBudgetMinor: 0,
    isFromDefault: false,
    showWeekly: false,
    weekSpentMinor: 0,
    perWeekMinor: null,
    weekAllowanceMinor: null,
    aheadOfPace: null,
    weekStartLeftMinor: null,
    weekStartDaysLeft: null,
    ...r,
  };
}

/** November 2026 plan report: weekly line (Groceries), from-default (Transport), carry-over (Dining), uncapped (Clothing, Gifts). */
export function budgetReportFixture(over: Partial<BudgetReport> = {}): BudgetReport {
  return {
    year: 2026,
    month: 11,
    canEdit: true,
    rows: [
      reportRow({
        categoryId: 3,
        categoryName: "Groceries",
        colorHex: "#2a78d6",
        spentMinor: 41200,
        templateLimitMinor: 60000,
        limitMinor: 60000,
        showWeekly: true,
        weekSpentMinor: 6000,
        perWeekMinor: 13846,
        weekAllowanceMinor: 15000,
        weekStartLeftMinor: 21429,
        weekStartDaysLeft: 10,
        aheadOfPace: false,
      }),
      reportRow({
        categoryId: 4,
        categoryName: "Transport",
        spentMinor: 9000,
        templateLimitMinor: 10000,
        limitMinor: 10000,
        defaultBudgetMinor: 10000,
        isFromDefault: true,
      }),
      reportRow({
        categoryId: 5,
        categoryName: "Dining",
        colorHex: "#eb6834",
        spentMinor: 30000,
        templateLimitMinor: 25000,
        limitMinor: 20000,
        carryOverEnabled: true,
        carryOverMinor: -5000,
      }),
      reportRow({ categoryId: 6, categoryName: "Clothing", spentMinor: 4500 }),
      reportRow({ categoryId: 7, categoryName: "Gifts", spentMinor: 0 }),
    ],
    ...over,
  };
}

export function lockFixture(over: Partial<NextMonthLock> = {}): NextMonthLock {
  return { year: 2026, month: 12, monthLabel: "December 2026", locked: false, autoLockEnabled: false, ...over };
}

export function categoriesAllFixture(): CategoryAdmin[] {
  const c = (
    id: number,
    name: string,
    kind: CategoryAdmin["kind"],
    group: CategoryAdmin["group"],
    extra: Partial<CategoryAdmin> = {},
  ): CategoryAdmin => ({
    id,
    name,
    kind,
    group,
    colorHex: null,
    icon: null,
    isArchived: false,
    showWeekly: false,
    ...extra,
  });
  return [
    c(3, "Groceries", "Expense", "Essentials", { colorHex: "#2a78d6", showWeekly: true }),
    c(4, "Transport", "Expense", "Essentials"),
    c(5, "Dining", "Expense", "Lifestyle", { colorHex: "#eb6834" }),
    c(14, "Vacation", "Expense", "Goals", { colorHex: "#1baf7a" }),
    c(10, "Salary", "Income", "Essentials"),
    c(20, "Takeout", "Expense", "Lifestyle", { isArchived: true }),
  ];
}

export function txnRow(partial: Partial<TransactionRow> = {}): TransactionRow {
  return {
    id: 100,
    amountMinor: 1000,
    categoryId: 3,
    categoryName: "Groceries",
    kind: "Expense",
    date: "2026-11-10",
    description: null,
    merchant: null,
    type: "Standard",
    loggedBy: null,
    ...partial,
  };
}

export function txnPageFixture(over: Partial<TransactionPage> = {}): TransactionPage {
  return {
    items: [
      txnRow({ id: 101, amountMinor: 4120, description: "Weekly shop", merchant: "FreshCo", date: "2026-11-18" }),
      txnRow({
        id: 102,
        amountMinor: 250000,
        categoryId: 10,
        categoryName: "Salary",
        kind: "Income",
        description: "Paycheque",
        date: "2026-11-15",
      }),
      txnRow({
        id: 103,
        amountMinor: 5000,
        categoryId: 99,
        categoryName: "Savings Transfer",
        type: "Transfer",
        description: "To Rainy day",
        date: "2026-11-12",
      }),
      txnRow({
        id: 104,
        amountMinor: 1850,
        categoryId: 5,
        categoryName: "Dining",
        description: null,
        merchant: "Cafe Luna",
        date: "2026-11-09",
      }),
      txnRow({ id: 105, amountMinor: 990, description: "Milk", loggedBy: "Sam", date: "2026-11-03" }),
    ],
    totalItems: 5,
    page: 0,
    pageSize: 25,
    canEdit: true,
    ...over,
  };
}

export function recurringFixture(): RecurringState {
  const base = {
    startDate: "2026-01-01",
    description: null,
    savingsAccountId: null,
    savingsAccountName: null,
    savingsAllocationAmountMinor: null,
    savingsAllocationPercentage: null,
    debtId: null,
    debtName: null,
    debtAllocationAmountMinor: null,
  };
  return {
    items: [
      {
        ...base,
        id: 1,
        categoryId: 10,
        categoryName: "Salary",
        kind: "Income",
        amountMinor: 250000,
        frequency: "BiWeekly",
        nextDueDate: "2026-11-28",
        isActive: true,
        savingsAccountId: 7,
        savingsAccountName: "Rainy day",
        savingsAllocationPercentage: 10,
      },
      {
        ...base,
        id: 2,
        categoryId: 11,
        categoryName: "Internet",
        kind: "Expense",
        amountMinor: 8000,
        frequency: "Monthly",
        nextDueDate: "2026-11-22",
        isActive: true,
        description: "Fibre",
      },
      {
        ...base,
        id: 3,
        categoryId: 12,
        categoryName: "Streaming",
        kind: "Expense",
        amountMinor: 1699,
        frequency: "Monthly",
        nextDueDate: "2026-12-05",
        isActive: false,
      },
      {
        ...base,
        id: 4,
        categoryId: 13,
        categoryName: "Car payment",
        kind: "Expense",
        amountMinor: 30000,
        frequency: "Monthly",
        nextDueDate: "2026-11-19",
        isActive: true,
        debtId: 9,
        debtName: "Car loan",
        debtAllocationAmountMinor: 5000,
      },
    ],
    savingsOptions: [{ id: 7, name: "Rainy day" }],
    debtOptions: [{ id: 9, name: "Car loan", balanceMinor: 820000 }],
  };
}

type GoalSeed = Pick<SavingsAccount, "id" | "name" | "balanceMinor"> & Partial<SavingsAccount>;

function goal(g: GoalSeed): SavingsAccount {
  return {
    targetMinor: null,
    progress: null,
    remainingMinor: null,
    isOwned: true,
    isArchived: false,
    currency: "CAD",
    ...g,
  };
}

function goals(): SavingsAccount[] {
  return [
    goal({ id: 1, name: "Emergency fund", balanceMinor: 420000, targetMinor: 1000000, progress: 0.42, remainingMinor: 580000 }),
    goal({ id: 2, name: "Holiday", balanceMinor: 150000, targetMinor: 150000, progress: 1, remainingMinor: 0 }),
    goal({ id: 3, name: "Rainy day", balanceMinor: 32000 }),
    goal({ id: 4, name: "House deposit", balanceMinor: 900000, targetMinor: 5000000, progress: 0.18, remainingMinor: 4100000, isOwned: false }),
    goal({ id: 5, name: "Sam's car", balanceMinor: 60000, isOwned: false }),
  ];
}

export function savingsFixture(): SavingsState {
  return {
    accounts: goals(),
    archived: [
      goal({ id: 9, name: "Old laptop", balanceMinor: 0, isArchived: true }),
      goal({ id: 10, name: "Concert", balanceMinor: 2500, isArchived: true }),
    ],
    checkingMinor: 245000,
    destinations: [
      { id: 1, name: "Emergency fund", isOwned: true, ownerDisplayName: null },
      { id: 2, name: "Holiday", isOwned: true, ownerDisplayName: null },
      { id: 3, name: "Rainy day", isOwned: true, ownerDisplayName: null },
      { id: 4, name: "House deposit", isOwned: false, ownerDisplayName: "Sam" },
    ],
  };
}

export function emptySavingsFixture(): SavingsState {
  return { accounts: [], archived: [], checkingMinor: 0, destinations: [] };
}

export function contributionsFixture(): SavingsContribution[] {
  return [
    { id: 101, amountMinor: 50000, date: "2026-11-03", source: "Manual", note: "Bonus" },
    { id: 102, amountMinor: 20000, date: "2026-10-15", source: "Transfer", note: null },
    { id: 103, amountMinor: -5000, date: "2026-10-01", source: "Reconciliation", note: null },
    { id: 104, amountMinor: -10000, date: "2026-09-20", source: "Manual", note: null },
  ];
}

type DebtSeed = Pick<Debt, "id" | "name" | "balanceMinor" | "originalMinor" | "paidOffMinor" | "progress" | "milestone"> &
  Partial<Debt>;

function debt(d: DebtSeed): Debt {
  return {
    isPaidOff: false,
    estimatedPayoffDate: null,
    isOwned: true,
    isArchived: false,
    currency: "CAD",
    ...d,
  };
}

export function debtsFixture(): DebtState {
  return {
    owned: [
      debt({ id: 1, name: "Car loan", balanceMinor: 840000, originalMinor: 1200000, paidOffMinor: 360000, progress: 0.3, milestone: "Quarter", estimatedPayoffDate: "2028-03-01" }),
      debt({ id: 2, name: "Credit card", balanceMinor: 0, originalMinor: 250000, paidOffMinor: 250000, progress: 1, milestone: "Complete", isPaidOff: true }),
      debt({ id: 3, name: "Student loan", balanceMinor: 1800000, originalMinor: 1800000, paidOffMinor: 0, progress: 0, milestone: "None" }),
    ],
    shared: [
      debt({ id: 4, name: "Family loan", balanceMinor: 300000, originalMinor: 600000, paidOffMinor: 300000, progress: 0.5, milestone: "Half", estimatedPayoffDate: "2027-06-01", isOwned: false }),
    ],
    archived: [
      debt({ id: 8, name: "Old phone plan", balanceMinor: 0, originalMinor: 40000, paidOffMinor: 40000, progress: 1, milestone: "Complete", isPaidOff: true, isArchived: true }),
    ],
  };
}

export function emptyDebtsFixture(): DebtState {
  return { owned: [], shared: [], archived: [] };
}

export function paymentsFixture(): DebtPayment[] {
  return [
    { id: 201, amountMinor: 30000, date: "2026-11-01", source: "Manual", note: "November" },
    { id: 202, amountMinor: 30000, date: "2026-10-01", source: "Paycheck", note: null },
    { id: 203, amountMinor: -12000, date: "2026-09-15", source: "Reconciliation", note: "Interest" },
  ];
}

export function accountsFixture(): AccountsState {
  const all = goals();
  return {
    checkingMinor: 245000,
    lifetimeIncomeMinor: 1260000,
    lifetimeExpenseMinor: 940000,
    netToSavingsMinor: 75000,
    savingsTotalMinor: 602000,
    totalAssetsMinor: 847000,
    debtTotalMinor: 2640000,
    netWorthMinor: -1793000,
    owned: all.slice(0, 3),
    shared: all.slice(3),
  };
}

export function emptyAccountsFixture(): AccountsState {
  return {
    checkingMinor: 0,
    lifetimeIncomeMinor: 0,
    lifetimeExpenseMinor: 0,
    netToSavingsMinor: 0,
    savingsTotalMinor: 0,
    totalAssetsMinor: 0,
    debtTotalMinor: 0,
    netWorthMinor: 0,
    owned: [],
    shared: [],
  };
}
