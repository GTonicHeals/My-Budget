using MyBudget.Features.Savings.Domain;

namespace MyBudget.Features.Savings.Dtos;

/// <summary>A savings goal plus the derived progress figures used by the UI.</summary>
public sealed record SavingsAccountSummary(SavingsAccount Account)
{
    /// <summary>Always true until sharing exists; shared goals will be listed but kept out of net-worth totals.</summary>
    public bool IsOwned { get; init; } = true;

    public long BalanceMinor => Account.CurrentBalanceMinor;
    public long? TargetMinor => Account.TargetAmountMinor;

    /// <summary>Progress toward the target in [0, 1]; null when no target is set.</summary>
    public double? Progress =>
        TargetMinor is { } target && target > 0
            ? Math.Clamp((double)BalanceMinor / target, 0, 1)
            : null;

    public long? RemainingMinor =>
        TargetMinor is { } target ? Math.Max(0, target - BalanceMinor) : null;
}
