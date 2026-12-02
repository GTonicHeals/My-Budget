using MyBudget.Features.Debts.Domain;

namespace MyBudget.Features.Debts.Dtos;

/// <summary>A payoff-progress milestone: the highest quarter of the debt cleared so far.</summary>
public enum DebtMilestone { None, Quarter, Half, ThreeQuarter, Complete }

/// <summary>A debt plus the derived payoff figures used by the UI.</summary>
public sealed record DebtSummary(Debt Debt)
{
    /// <summary>True when the requesting user owns the debt; false for one shared with them, which stays out of net-worth totals.</summary>
    public bool IsOwned { get; init; } = true;

    /// <summary>
    /// Projected date the balance reaches zero at the current automated-allocation rate, or null when no
    /// active recurring item pays toward this debt (or it is already cleared). See <see cref="Services.DebtForecast"/>.
    /// </summary>
    public DateOnly? EstimatedPayoffDate { get; init; }

    public long BalanceMinor => Debt.CurrentBalanceMinor;
    public long OriginalMinor => Debt.OriginalPrincipalMinor;

    /// <summary>Amount paid off so far (original minus remaining), never negative.</summary>
    public long PaidOffMinor => Math.Max(0, OriginalMinor - BalanceMinor);

    /// <summary>Payoff progress in [0, 1]; null when the original principal is zero, so there is no division by zero.</summary>
    public double? Progress => OriginalMinor > 0 ? Math.Clamp((double)PaidOffMinor / OriginalMinor, 0, 1) : null;

    public bool IsPaidOff => BalanceMinor <= 0;

    /// <summary>The highest payoff milestone reached, from the 25/50/75/100% thresholds.</summary>
    public DebtMilestone Milestone => Progress switch
    {
        null => DebtMilestone.None,
        >= 1.00 => DebtMilestone.Complete,
        >= 0.75 => DebtMilestone.ThreeQuarter,
        >= 0.50 => DebtMilestone.Half,
        >= 0.25 => DebtMilestone.Quarter,
        _ => DebtMilestone.None,
    };
}
