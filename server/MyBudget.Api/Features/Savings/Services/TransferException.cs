namespace MyBudget.Features.Savings.Services;

/// <summary>
/// A domain-level transfer failure (insufficient funds, unknown or archived goal, invalid amount).
/// Carries a user-safe message the UI can show directly.
/// </summary>
public sealed class TransferException(string message) : Exception(message);
