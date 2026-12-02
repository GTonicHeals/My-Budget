using MyBudget.Features.Savings.Domain;

namespace MyBudget.Features.Savings.Dtos;

/// <summary>
/// A savings goal that can receive a transfer for the requesting user: their own, or one shared with them as Editor.
/// <see cref="OwnerDisplayName"/> is the owner's display name for a shared goal, null for the user's own.
/// </summary>
public sealed record TransferDestination(SavingsAccount Account, bool IsOwned, string? OwnerDisplayName);
