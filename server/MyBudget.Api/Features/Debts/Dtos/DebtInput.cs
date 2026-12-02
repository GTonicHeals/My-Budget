namespace MyBudget.Features.Debts.Dtos;

/// <summary>
/// Input for creating or updating a debt. Amounts are decimals in major units. When
/// <paramref name="CurrentBalance"/> is null on create the balance starts at the original principal (a
/// brand-new loan); supply it to seed a debt that is already partly paid down.
/// </summary>
public sealed record DebtInput(string Name, decimal OriginalPrincipal, decimal? CurrentBalance = null, string Currency = "CAD");
