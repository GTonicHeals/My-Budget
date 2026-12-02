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
