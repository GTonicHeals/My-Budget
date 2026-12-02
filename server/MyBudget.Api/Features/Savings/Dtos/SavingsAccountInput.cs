namespace MyBudget.Features.Savings.Dtos;

/// <summary>Input for creating or updating a savings goal. Target is a decimal in major units.</summary>
public sealed record SavingsAccountInput(string Name, decimal? Target, string Currency = "CAD");
