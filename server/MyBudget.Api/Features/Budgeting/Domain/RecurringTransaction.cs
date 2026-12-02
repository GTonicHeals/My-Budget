using MyBudget.Data;
using MyBudget.Features.Debts.Domain;
using MyBudget.Features.Savings.Domain;

namespace MyBudget.Features.Budgeting.Domain;

/// <summary>How often a <see cref="RecurringTransaction"/> repeats.</summary>
public enum RecurrenceFrequency
{
    Weekly = 0,
    BiWeekly = 1,
    Monthly = 2,
    Annually = 3,
}

/// <summary>
/// A recurring transaction profile (e.g. bi-weekly salary). It is a template plus a schedule: the
/// generation engine materialises concrete <see cref="Transaction"/> rows from it whenever
/// <see cref="NextDueDate"/> falls due. Amount is stored in integer minor units (cents).
/// </summary>
public class RecurringTransaction
{
    public int Id { get; set; }
    public string UserId { get; set; } = default!;
    public int CategoryId { get; set; }

    // Template applied to each generated transaction.
    public long AmountMinor { get; set; }
    public string Currency { get; set; } = "CAD";
    public string? Description { get; set; }
    public string? Merchant { get; set; }

    // Schedule.
    public RecurrenceFrequency Frequency { get; set; }
    public DateOnly StartDate { get; set; }
    public DateOnly NextDueDate { get; set; }
    public DateOnly? LastGeneratedDate { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    // Optional automated savings allocation. When SavingsAccountId is set, each generated occurrence diverts
    // part of the amount into that goal. A flat amount (minor units) takes precedence over a percentage.
    public int? SavingsAccountId { get; set; }
    public long? SavingsAllocationAmountMinor { get; set; }
    public decimal? SavingsAllocationPercentage { get; set; }

    // Optional automated debt payoff. When DebtId is set, each generated occurrence diverts a flat amount
    // (minor units) toward that debt's balance, before the remainder is logged.
    public int? DebtId { get; set; }
    public long? DebtAllocationAmountMinor { get; set; }

    /// <summary>The user who created this profile; stamped onto generated transactions. Set null if that user is deleted.</summary>
    public string? CreatedByUserId { get; set; }

    /// <summary>Set when this profile was brought from a partner's personal budget into a joint budget; null otherwise. No FK (the joint budget row is deleted on leave, after rows are sent back).</summary>
    public int? ImportedViaJointBudgetId { get; set; }

    /// <summary>The partner's original personal category for an imported profile; null if not imported or the category was deleted.</summary>
    public int? ImportedFromCategoryId { get; set; }

    public Category Category { get; set; } = default!;
    public AppUser User { get; set; } = default!;
    public SavingsAccount? SavingsAccount { get; set; }
    public Debt? Debt { get; set; }

    /// <summary>
    /// How much of an <paramref name="incomeMinor"/> occurrence is diverted into the savings goal, clamped to
    /// [0, incomeMinor]. A flat amount wins over a percentage; 0 when no goal is configured.
    /// </summary>
    public long ComputeAllocationMinor(long incomeMinor)
    {
        if (SavingsAccountId is null || incomeMinor <= 0)
            return 0;

        long allocation;
        if (SavingsAllocationAmountMinor is { } flat)
            allocation = flat;
        else if (SavingsAllocationPercentage is { } pct)
            allocation = (long)Math.Round(incomeMinor * (pct / 100m), MidpointRounding.AwayFromZero);
        else
            return 0;

        return Math.Clamp(allocation, 0, incomeMinor);
    }

    /// <summary>Returns the date one cadence step after <paramref name="date"/>.</summary>
    public static DateOnly Advance(DateOnly date, RecurrenceFrequency frequency) => frequency switch
    {
        RecurrenceFrequency.Weekly => date.AddDays(7),
        RecurrenceFrequency.BiWeekly => date.AddDays(14),
        RecurrenceFrequency.Monthly => date.AddMonths(1),
        RecurrenceFrequency.Annually => date.AddYears(1), // Feb 29 clamps to Feb 28 in non-leap years
        _ => throw new ArgumentOutOfRangeException(nameof(frequency), frequency, "Unknown recurrence frequency."),
    };

    /// <summary>
    /// The occurrence after <paramref name="occurrence"/>, anchored to the schedule's
    /// <paramref name="startDate"/> day-of-month so month-end schedules don't drift (Jan 31 gives Feb 28,
    /// then Mar 31, not Mar 28). Weekly and bi-weekly are plain day steps.
    /// </summary>
    public static DateOnly NextAfter(DateOnly occurrence, RecurrenceFrequency frequency, DateOnly startDate)
    {
        var next = Advance(occurrence, frequency);
        if (frequency is RecurrenceFrequency.Monthly or RecurrenceFrequency.Annually)
        {
            var day = Math.Min(startDate.Day, DateTime.DaysInMonth(next.Year, next.Month));
            next = new DateOnly(next.Year, next.Month, day);
        }
        return next;
    }
}
