using MyBudget.Features.Budgeting.Domain;

namespace MyBudget.Features.Debts.Services;

/// <summary>
/// Pure payoff-forecast maths for a debt fed by recurring allocations. Each recurring item pays a flat amount at
/// its own cadence, so every cadence is normalised to an average monthly rate, the rates are summed, and the
/// remaining balance is divided by that rate. There is no interest. Side-effect free, so it needs no database.
/// </summary>
public static class DebtForecast
{
    /// <summary>Beyond this many months a forecast is noise; clamp so a token allocation cannot produce an absurd date.</summary>
    public const int MaxHorizonMonths = 1200; // 100 years

    /// <summary>Average occurrences per month: weekly is 52/12, bi-weekly 26/12, monthly 1, annually 1/12.</summary>
    public static decimal MonthlyOccurrences(RecurrenceFrequency frequency) => frequency switch
    {
        RecurrenceFrequency.Weekly => 52m / 12m,
        RecurrenceFrequency.BiWeekly => 26m / 12m,
        RecurrenceFrequency.Monthly => 1m,
        RecurrenceFrequency.Annually => 1m / 12m,
        _ => throw new ArgumentOutOfRangeException(nameof(frequency), frequency, "Unknown recurrence frequency."),
    };

    /// <summary>Sums payments into one monthly-normalised allocation (minor units), rounded to the nearest cent. 0 for none.</summary>
    public static long MonthlyAllocationMinor(IEnumerable<(long AmountMinor, RecurrenceFrequency Frequency)> payments)
    {
        ArgumentNullException.ThrowIfNull(payments);
        var perMonth = payments.Sum(p => p.AmountMinor * MonthlyOccurrences(p.Frequency));
        return (long)Math.Round(perMonth, MidpointRounding.AwayFromZero);
    }

    /// <summary>
    /// Estimated payoff date for <paramref name="balanceMinor"/> at a monthly-normalised allocation, counted from
    /// <paramref name="asOf"/>. Null when nothing is owed or nothing is being paid.
    /// </summary>
    public static DateOnly? EstimatePayoffDate(long balanceMinor, long monthlyAllocationMinor, DateOnly asOf)
    {
        if (balanceMinor <= 0 || monthlyAllocationMinor <= 0)
            return null;

        var months = (int)Math.Min(MaxHorizonMonths, Math.Ceiling((decimal)balanceMinor / monthlyAllocationMinor));
        return asOf.AddMonths(months);
    }
}
