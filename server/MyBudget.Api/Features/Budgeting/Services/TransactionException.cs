namespace MyBudget.Features.Budgeting.Services;

/// <summary>Validation rejection for a transaction write (bad amount, unavailable category). The message is user-facing.</summary>
public sealed class TransactionException(string message) : Exception(message);
