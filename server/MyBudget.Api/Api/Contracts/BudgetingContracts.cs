using MyBudget.Features.Budgeting.Domain;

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
