namespace MyBudget.Features.Budgeting.Dtos;

/// <summary>Input for creating/updating a transaction. Amount is a decimal in major units (dollars).</summary>
public sealed record TransactionInput(
    int CategoryId,
    decimal Amount,
    DateOnly Date,
    string Currency = "CAD",
    string? Description = null,
    string? Merchant = null);
