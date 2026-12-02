using MyBudget.Features.Budgeting.Domain;

namespace MyBudget.Features.Budgeting.Dtos;

/// <summary>
/// Input for creating/updating a recurring transaction profile. Amounts are decimals in major units (dollars).
/// An optional savings-goal allocation (a flat amount or a percentage, the flat amount winning) and an optional
/// flat debt payoff divert part of each generated occurrence.
/// </summary>
public sealed record RecurringTransactionInput(
    int CategoryId,
    decimal Amount,
    RecurrenceFrequency Frequency,
    DateOnly StartDate,
    string Currency = "CAD",
    string? Description = null,
    string? Merchant = null,
    int? SavingsAccountId = null,
    decimal? SavingsAllocationAmount = null,
    decimal? SavingsAllocationPercentage = null,
    int? DebtId = null,
    decimal? DebtAllocationAmount = null);

/// <summary>A savings goal the caller may allocate recurring income to.</summary>
public sealed record AllocationGoalOption(int Id, string Name);

/// <summary>An unpaid debt the caller may allocate recurring income to.</summary>
public sealed record AllocationDebtOption(int Id, string Name, long BalanceMinor);
