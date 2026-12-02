using MyBudget.Features.Budgeting.Domain;

namespace MyBudget.Features.Budgeting.Services;

/// <summary>One month's inputs to the leftover maths: its budget row (if any) and what was spent.</summary>
public readonly record struct MonthFacts(long? RowLimitMinor, bool? RowCarry, long SpentMinor);

/// <summary>Pure leftover maths for a category that has a <see cref="CarryOverPlan"/>.</summary>
public static class CarryOverMath
{
    /// <summary>The month's row limit, else the standing default (when positive), else null (no budget).</summary>
    public static long? Allowance(long? rowLimitMinor, long defaultMinor) =>
        rowLimitMinor ?? (defaultMinor > 0 ? defaultMinor : null);

    /// <summary>Whether roll-over was on in a month: the row's flag, else the default's flag.</summary>
    public static bool CarryOn(bool? rowCarry, long defaultMinor, bool defaultCarry) =>
        rowCarry ?? (defaultMinor > 0 && defaultCarry);

    /// <summary>
    /// Sums the leftover feeding <paramref name="viewedIndex"/> (month index = Year*12 + Month-1).
    /// Picks before the start (or the viewed month, if earlier) count or are ignored as chosen; months from the start up
    /// to (not including) the viewed month count automatically when they had a budget and roll-over on.
    /// </summary>
    public static long PlanCarry(
        IReadOnlyDictionary<int, CarryMonthTreatment> picks, int startIndex, int viewedIndex,
        long defaultMinor, bool defaultCarry, Func<int, MonthFacts> facts)
    {
        // Viewing a month before the start only sees the picks that precede it (their legacy amount).
        var cut = Math.Min(startIndex, viewedIndex);
        long carry = 0;
        foreach (var (index, treatment) in picks)
        {
            if (index >= cut || treatment != CarryMonthTreatment.Count)
                continue;
            var f = facts(index);
            carry += (Allowance(f.RowLimitMinor, defaultMinor) ?? 0) - f.SpentMinor;
        }

        for (var index = startIndex; index < viewedIndex; index++)
        {
            var f = facts(index);
            if (Allowance(f.RowLimitMinor, defaultMinor) is { } allowance
                && CarryOn(f.RowCarry, defaultMinor, defaultCarry))
                carry += allowance - f.SpentMinor;
        }
        return carry;
    }
}
