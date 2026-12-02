using MyBudget.Features.Budgeting.Domain;
using MyBudget.Features.Budgeting.Dtos;

namespace MyBudget.Api;

// Request/response records for the budgeting endpoints. Property names are the wire contract
// (camelCase JSON, enums as strings) and must match src/api/types.ts.

public sealed record CategoryResponse(int Id, string Name, CategoryKind Kind, BudgetGroup Group, string? ColorHex, string? Icon);

/// <summary>Manager view of a category: includes archived state and the weekly-view flag.</summary>
public sealed record CategoryAdminResponse(
    int Id, string Name, CategoryKind Kind, BudgetGroup Group, string? ColorHex, string? Icon, bool IsArchived,
    bool ShowWeekly = false);

/// <summary>Create a category. <c>Group</c> applies to expense categories (income ignores it).</summary>
public sealed record CreateCategoryRequest(string Name, CategoryKind Kind, BudgetGroup Group, string? ColorHex, bool ShowWeekly = false);

/// <summary>Rename and/or recolor a category. Kind is immutable by design. <c>ShowWeekly</c> null leaves the flag unchanged.</summary>
public sealed record UpdateCategoryRequest(string Name, string? ColorHex, bool? ShowWeekly = null);

public sealed record SetGroupRequest(BudgetGroup Group);

public sealed record SetShowWeeklyRequest(bool ShowWeekly);

/// <summary>Add/edit a transaction. <c>Amount</c> is dollars (at most two decimals). <c>OwnerId</c> null/self = the caller's own budget.</summary>
public sealed record AddTransactionRequest(
    decimal Amount, int CategoryId, DateOnly Date, string? Description, string? Merchant, string? OwnerId = null);

public sealed record TransactionResponse(
    int Id, long AmountMinor, int CategoryId, DateOnly Date, string? Description, string? Merchant);

/// <summary>One ledger row. <c>LoggedBy</c> is always null until sharing exists.</summary>
public sealed record TransactionListItem(
    int Id, long AmountMinor, int CategoryId, string CategoryName, CategoryKind Kind,
    DateOnly Date, string? Description, string? Merchant, TransactionType Type, string? LoggedBy = null);

public sealed record PagedTransactions(
    IReadOnlyList<TransactionListItem> Items, int TotalItems, int Page, int PageSize, bool CanEdit = true);

/// <summary>
/// One row of the monthly Cap table. <c>TemplateLimitMinor</c> is the editable baseline Cap;
/// <c>LimitMinor</c> the effective Cap in force (template + Carry-over, floored at 0). The weekly-view
/// fields are null unless the category has <c>ShowWeekly</c> on, a Cap, and the month is the current one.
/// </summary>
public sealed record BudgetReportRow(
    int CategoryId, string CategoryName, string? ColorHex,
    long SpentMinor, long? TemplateLimitMinor, long? LimitMinor,
    long CarryOverMinor, bool CarryOverEnabled,
    long DefaultBudgetMinor, bool IsFromDefault,
    bool ShowWeekly, long WeekSpentMinor, long? PerWeekMinor,
    long? WeekAllowanceMinor, bool? AheadOfPace,
    long? WeekStartLeftMinor, int? WeekStartDaysLeft);

/// <summary>The Cap table for a month: the expense rows plus whether the viewer may edit them.</summary>
public sealed record BudgetReport(int Year, int Month, bool CanEdit, IReadOnlyList<BudgetReportRow> Rows);

/// <summary>Set (or clear, when 0) one category's monthly Cap. <c>Limit</c> is dollars. <c>OwnerId</c> null = own budget.</summary>
public sealed record SetCapRequest(int CategoryId, int Year, int Month, decimal Limit, bool EnableCarryOver, string? OwnerId);

/// <summary>Set (or clear, when 0) a category's Default cap. <c>Amount</c> is dollars. <c>OwnerId</c> null = own budget.</summary>
public sealed record SetDefaultRequest(int CategoryId, decimal Amount, bool EnableCarryOver, string? OwnerId);

public sealed record CopyPreviousBudgetsRequest(int Year, int Month, string? OwnerId);

public sealed record CopyPreviousBudgetsResponse(int Copied);

/// <summary>
/// Save a category's Carry-over plan for a month and turn Carry-over on for it. <c>Limit</c> is the month's
/// Cap in dollars (the client sends <c>limitDollars</c> as <c>limit</c>). <c>OwnerId</c> null = own budget.
/// </summary>
public sealed record SaveCarryPlanRequest(
    int CategoryId, int Year, int Month, CarryOverMode Mode, YearMonth? RangeFrom, YearMonth? RangeTo,
    IReadOnlyList<CarryPick> Months, decimal Limit, bool KeepStart, string? OwnerId);

/// <summary>The next month's Lock state (<c>NextMonthLock</c> in src/api/types.ts).</summary>
public sealed record NextMonthLockResponse(int Year, int Month, string MonthLabel, bool Locked, bool AutoLockEnabled);

public sealed record LockNextMonthRequest(bool Lock);

// Settings (SettingsState / BudgetOwner / SettingsJoint in src/api/types.ts).
public sealed record BudgetOwnerResponse(string OwnerId, string Label, bool IsSelf, bool CanEdit);

public sealed record SettingsJoint(string Status, bool LedgerIsMine, string PartnerName);

public sealed record SettingsState(
    string? DisplayName, string? Email, string Version, string? DefaultBudgetOwnerId,
    IReadOnlyList<BudgetOwnerResponse> Owners, MyBudget.Data.ThemeChoice Theme, bool AutoLockNextMonth,
    string? DefaultTransactionBudgetOwnerId, IReadOnlyList<BudgetOwnerResponse>? JointBudgets, SettingsJoint? Joint);

public sealed record SetAutoLockRequest(bool Enabled);

public sealed record SetOwnerRequest(string? OwnerId);

public sealed record SetThemeRequest(string? Theme);

// Recurring transactions (RecurringItem / RecurringState / SaveRecurringInput in src/api/types.ts).

/// <summary>
/// Save a recurring item. <c>Amount</c> is dollars. The allocation fields mirror the client's input so a
/// non-null savings goal or debt can be rejected; allocations arrive in a later slice.
/// </summary>
public sealed record SaveRecurringRequest(
    int CategoryId, decimal Amount, RecurrenceFrequency Frequency, DateOnly StartDate, string? Description,
    int? SavingsAccountId = null, decimal? SavingsAllocationAmount = null, decimal? SavingsAllocationPercentage = null,
    int? DebtId = null, decimal? DebtAllocationAmount = null);

public sealed record SetRecurringActiveRequest(bool IsActive);

/// <summary>One recurring item. The allocation fields are always null until savings goals and debts exist.</summary>
public sealed record RecurringItemResponse(
    int Id, int CategoryId, string CategoryName, CategoryKind Kind, long AmountMinor, RecurrenceFrequency Frequency,
    DateOnly StartDate, DateOnly NextDueDate, bool IsActive, string? Description,
    int? SavingsAccountId, string? SavingsAccountName, long? SavingsAllocationAmountMinor,
    decimal? SavingsAllocationPercentage, int? DebtId, string? DebtName, long? DebtAllocationAmountMinor);

public sealed record RecurringSavingsOption(int Id, string Name);

public sealed record RecurringDebtOption(int Id, string Name, long BalanceMinor);

public sealed record RecurringStateResponse(
    IReadOnlyList<RecurringItemResponse> Items,
    IReadOnlyList<RecurringSavingsOption> SavingsOptions,
    IReadOnlyList<RecurringDebtOption> DebtOptions);
