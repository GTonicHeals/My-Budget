using FluentAssertions;
using MyBudget.Features.Budgeting.Services;

namespace MyBudget.Tests.Budgeting;

/// <summary>
/// The pure weekly-view maths behind the Budgets page "≈ $X/wk · This week: $Y left" line. October 2026
/// runs Thu 1 – Sat 31, so its first ISO week is Thu 1 – Sun 4 and its last is Mon 26 – Sat 31.
/// </summary>
public class WeeklyAllowanceTests
{
    [Fact]
    public void Window_mid_month_is_the_full_Monday_to_Sunday_week()
    {
        var w = WeeklyAllowance.WindowFor(new DateOnly(2026, 10, 14));
        w.Start.Should().Be(new DateOnly(2026, 10, 12));
        w.End.Should().Be(new DateOnly(2026, 10, 18));
        w.Days.Should().Be(7);
        w.DaysToMonthEnd.Should().Be(20);
    }

    [Fact]
    public void Window_is_clipped_to_the_month_at_both_ends()
    {
        var first = WeeklyAllowance.WindowFor(new DateOnly(2026, 10, 2));
        first.Start.Should().Be(new DateOnly(2026, 10, 1));
        first.End.Should().Be(new DateOnly(2026, 10, 4));

        var last = WeeklyAllowance.WindowFor(new DateOnly(2026, 10, 28));
        last.Start.Should().Be(new DateOnly(2026, 10, 26));
        last.End.Should().Be(new DateOnly(2026, 10, 31));
        last.DaysToMonthEnd.Should().Be(6);
    }

    [Fact]
    public void PerWeek_is_cap_times_seven_over_days_in_month()
        => WeeklyAllowance.PerWeekMinor(70_000, 31).Should().Be(15_806); // $700 × 7 / 31 = $158.06

    [Fact]
    public void Allowance_mid_month_splits_the_remainder_over_the_days_left()
        // $700 cap, $200 spent before Mon 12 → $500 over 20 days, 7 of them this week = $175.
        => WeeklyAllowance.AllowanceMinor(70_000, 20_000, new DateOnly(2026, 10, 14)).Should().Be(17_500);

    [Fact]
    public void Allowance_first_partial_week_gets_its_share_of_the_month()
        // Thu 1 – Sun 4 is 4 of October's 31 days: $310 × 4/31 = $40.
        => WeeklyAllowance.AllowanceMinor(31_000, 0, new DateOnly(2026, 10, 2)).Should().Be(4_000);

    [Fact]
    public void Allowance_last_partial_week_gets_everything_left()
        => WeeklyAllowance.AllowanceMinor(70_000, 60_000, new DateOnly(2026, 10, 28)).Should().Be(10_000);

    [Fact]
    public void Allowance_one_day_week_at_month_start()
        // Sun 1 Nov 2026 is the tail of an ISO week that began in October: one day of 30.
        => WeeklyAllowance.AllowanceMinor(30_000, 0, new DateOnly(2026, 11, 1)).Should().Be(1_000);

    [Fact]
    public void Overspending_earlier_shrinks_this_week()
        => WeeklyAllowance.AllowanceMinor(70_000, 40_000, new DateOnly(2026, 10, 14))
            .Should().Be(10_500).And.BeLessThan(17_500);

    [Fact]
    public void Underspending_earlier_grows_this_week_above_the_flat_rate()
        => WeeklyAllowance.AllowanceMinor(70_000, 0, new DateOnly(2026, 10, 14))
            .Should().Be(24_500).And.BeGreaterThan(WeeklyAllowance.PerWeekMinor(70_000, 31));

    [Fact]
    public void Zero_cap_gives_no_allowance()
    {
        WeeklyAllowance.AllowanceMinor(0, 0, new DateOnly(2026, 10, 14)).Should().Be(0);
        WeeklyAllowance.PerWeekMinor(0, 31).Should().Be(0);
    }

    [Fact]
    public void Negative_remaining_is_floored_at_zero()
        => WeeklyAllowance.AllowanceMinor(70_000, 80_000, new DateOnly(2026, 10, 14)).Should().Be(0);

    [Theory]
    // Wed Oct 14 → day 3 of the Mon 12–Sun 18 week, elapsed 3/7 ≈ 0.429; ahead once spent/allowance > ≈ 0.529.
    [InlineData(5_300, 10_000, true)]
    [InlineData(5_200, 10_000, false)]
    [InlineData(10_000, 10_000, true)]
    public void Week_pace_is_ahead_when_week_spend_share_beats_elapsed_week_share_by_ten_points(long weekSpent, long allowance, bool ahead)
        => WeeklyAllowance.WeekAheadOfPace(weekSpent, allowance, new DateOnly(2026, 10, 14)).Should().Be(ahead);

    [Theory]
    [InlineData(0, 10_000)]       // nothing spent this week: no pace to judge, so no badge
    [InlineData(10_001, 10_000)]  // already over the week's allowance: the line says "over" instead
    [InlineData(500, 0)]          // no allowance left at all
    public void Week_pace_is_hidden_when_it_says_nothing_useful(long weekSpent, long allowance)
        => WeeklyAllowance.WeekAheadOfPace(weekSpent, allowance, new DateOnly(2026, 10, 14)).Should().BeNull();

    [Fact]
    public void Days_left_from_week_start_counts_the_clipped_week_start_to_month_end()
    {
        WeeklyAllowance.WindowFor(new DateOnly(2026, 10, 14)).DaysToMonthEnd.Should().Be(20); // Mon 12 → 31
        WeeklyAllowance.WindowFor(new DateOnly(2026, 10, 2)).DaysToMonthEnd.Should().Be(31);  // clipped to the 1st
    }
}
