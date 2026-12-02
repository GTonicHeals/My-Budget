using MyBudget.Data;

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

    /// <summary>The user who created this profile; stamped onto generated transactions. Set null if that user is deleted.</summary>
    public string? CreatedByUserId { get; set; }

    public Category Category { get; set; } = default!;
    public AppUser User { get; set; } = default!;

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
