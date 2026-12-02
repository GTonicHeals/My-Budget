using MyBudget.Features.Budgeting.Domain;

namespace MyBudget.Features.Budgeting.Dtos;

/// <summary>Input for creating/updating a recurring transaction profile. Amount is a decimal in major units (dollars).</summary>
public sealed record RecurringTransactionInput(
    int CategoryId,
    decimal Amount,
    RecurrenceFrequency Frequency,
    DateOnly StartDate,
    string Currency = "CAD",
    string? Description = null,
    string? Merchant = null);
