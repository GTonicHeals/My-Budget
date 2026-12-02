namespace MyBudget.Features.Budgeting.Services;

/// <summary>A Lock request that can't be honoured; the message is safe to show to the user verbatim.</summary>
public sealed class BudgetLockException(string message) : Exception(message);
