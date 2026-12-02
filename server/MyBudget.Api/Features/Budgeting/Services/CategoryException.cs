namespace MyBudget.Features.Budgeting.Services;

/// <summary>
/// Domain rejection from category management (duplicate name, blank name, not found). The message
/// is user-facing: the SPA shows it verbatim.
/// </summary>
public sealed class CategoryException(string message) : Exception(message);
