namespace MyBudget.Features.Budgeting.Services;

/// <summary>
/// Pure maths for the Budgets page weekly view ("$700/mo ≈ $158/wk · This week: $58 left").
/// Weeks are ISO (Monday–Sunday, like the weekly check-in), clipped to the month. Everything takes the
/// clock date as an argument so it never reads the wall clock; all amounts are integer minor units.
/// </summary>
public static class WeeklyAllowance
{
    /// <summary>Week-spend share must beat the elapsed share of the week by this much to read "ahead of pace".</summary>
    public const double PaceMargin = 0.10;

    /// <summary>The part of <paramref name="today"/>'s ISO week that falls inside its month.</summary>
    public readonly record struct Window(DateOnly Start, DateOnly End, DateOnly MonthEnd)
    {
        public int Days => End.DayNumber - Start.DayNumber + 1;

        /// <summary>Days from <see cref="Start"/> to the month end, both inclusive.</summary>
        public int DaysToMonthEnd => MonthEnd.DayNumber - Start.DayNumber + 1;
    }

    public static Window WindowFor(DateOnly today)
    {
        var monday = today.AddDays(-(((int)today.DayOfWeek + 6) % 7));
        var first = new DateOnly(today.Year, today.Month, 1);
        var monthEnd = first.AddMonths(1).AddDays(-1);
        var start = monday < first ? first : monday;
        var sunday = monday.AddDays(6);
        var end = sunday > monthEnd ? monthEnd : sunday;
        return new Window(start, end, monthEnd);
    }

    /// <summary>The flat weekly equivalent of a monthly cap: cap × 7 ÷ days in month.</summary>
    public static long PerWeekMinor(long capMinor, int daysInMonth)
        => capMinor <= 0 ? 0 : RoundDiv(capMinor * 7, daysInMonth);

    /// <summary>
    /// This week's allowance: what was left of the cap when the week started, spread evenly over the
    /// days left in the month, times this week's (in-month) days. Earlier over/underspend therefore
    /// shrinks/grows the week; a cap already blown before the week started gives 0.
    /// </summary>
    public static long AllowanceMinor(long capMinor, long spentBeforeWeekMinor, DateOnly today)
    {
        var remaining = Math.Max(0, capMinor - spentBeforeWeekMinor);
        if (remaining == 0)
            return 0;
        var w = WindowFor(today);
        return RoundDiv(remaining * w.Days, w.DaysToMonthEnd);
    }

    /// <summary>
    /// The week's pace badge, judged against the same allowance the line shows: true ("ahead of pace") when
    /// this week's spend ÷ allowance beats the elapsed share of the in-month week (today counted) by more
    /// than <see cref="PaceMargin"/>, false ("on pace") otherwise. Null — no badge — when nothing has been
    /// spent this week (there's no pace to judge; earlier overspend already shrank the allowance), when
    /// the week is already over its allowance (the line says "over"), or when there's no allowance.
    /// </summary>
    public static bool? WeekAheadOfPace(long weekSpentMinor, long allowanceMinor, DateOnly today)
    {
        if (weekSpentMinor <= 0 || allowanceMinor <= 0 || weekSpentMinor > allowanceMinor)
            return null;
        var w = WindowFor(today);
        var elapsed = (double)(today.DayNumber - w.Start.DayNumber + 1) / w.Days;
        return (double)weekSpentMinor / allowanceMinor > elapsed + PaceMargin;
    }

    private static long RoundDiv(long numerator, long denominator)
        => (long)Math.Round((decimal)numerator / denominator, MidpointRounding.AwayFromZero);
}
