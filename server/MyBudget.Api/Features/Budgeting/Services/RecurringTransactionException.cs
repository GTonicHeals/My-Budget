namespace MyBudget.Features.Budgeting.Services;

/// <summary>A recurring save was rejected (bad amount, unavailable category). The message is user-facing.</summary>
public sealed class RecurringTransactionException(string message) : Exception(message);
