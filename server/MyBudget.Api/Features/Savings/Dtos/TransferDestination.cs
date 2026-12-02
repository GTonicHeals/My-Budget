using MyBudget.Features.Savings.Domain;

namespace MyBudget.Features.Savings.Dtos;

/// <summary>
/// A savings goal that can receive a transfer for the requesting user. Until sharing exists every
/// destination is owned, so <see cref="OwnerDisplayName"/> is always null.
/// </summary>
public sealed record TransferDestination(SavingsAccount Account, bool IsOwned, string? OwnerDisplayName);
