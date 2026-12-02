using FluentAssertions;
using MyBudget.Features.Budgeting.Domain;
using MyBudget.Features.Debts.Domain;
using MyBudget.Features.Debts.Dtos;
using MyBudget.Features.Debts.Services;

namespace MyBudget.Tests.Debts;

/// <summary>The payoff-forecast maths and the milestone thresholds. Both are pure, so no database.</summary>
public class DebtForecastTests
{
    private static readonly DateOnly Jan2026 = new(2026, 1, 1);

    [Theory]
    [InlineData(RecurrenceFrequency.Monthly, 1)]
    [InlineData(RecurrenceFrequency.Weekly, 52d / 12d)]
    [InlineData(RecurrenceFrequency.BiWeekly, 26d / 12d)]
    [InlineData(RecurrenceFrequency.Annually, 1d / 12d)]
    public void Cadences_normalise_to_their_average_monthly_occurrence(RecurrenceFrequency freq, double expected)
        => ((double)DebtForecast.MonthlyOccurrences(freq)).Should().BeApproximately(expected, 1e-9);

    [Fact]
    public void Weekly_and_biweekly_allocations_are_scaled_up_to_a_monthly_rate()
    {
        DebtForecast.MonthlyAllocationMinor([(10_000, RecurrenceFrequency.Weekly)]).Should().Be(43_333);
        DebtForecast.MonthlyAllocationMinor([(10_000, RecurrenceFrequency.BiWeekly)]).Should().Be(21_667);
        DebtForecast.MonthlyAllocationMinor([(10_000, RecurrenceFrequency.Monthly)]).Should().Be(10_000);
    }

    [Fact]
    public void Multiple_schedules_against_one_debt_are_summed()
        => DebtForecast.MonthlyAllocationMinor([(10_000, RecurrenceFrequency.Monthly), (5_000, RecurrenceFrequency.Monthly)])
            .Should().Be(15_000);

    [Fact]
    public void Payoff_date_divides_balance_by_the_monthly_rate_rounding_up()
    {
        DebtForecast.EstimatePayoffDate(60_000, 10_000, Jan2026).Should().Be(new DateOnly(2026, 7, 1));
        DebtForecast.EstimatePayoffDate(65_000, 10_000, Jan2026).Should().Be(new DateOnly(2026, 8, 1));
    }

    [Fact]
    public void No_balance_or_no_allocation_means_no_forecast()
    {
        DebtForecast.EstimatePayoffDate(0, 10_000, Jan2026).Should().BeNull();
        DebtForecast.EstimatePayoffDate(60_000, 0, Jan2026).Should().BeNull();
    }

    [Fact]
    public void A_token_allocation_is_clamped_to_the_horizon_instead_of_overflowing()
        => DebtForecast.EstimatePayoffDate(100_000_000, 1, Jan2026)
            .Should().Be(Jan2026.AddMonths(DebtForecast.MaxHorizonMonths));

    [Theory]
    [InlineData(10_000, DebtMilestone.None)]
    [InlineData(7_600, DebtMilestone.None)]
    [InlineData(7_500, DebtMilestone.Quarter)]
    [InlineData(5_000, DebtMilestone.Half)]
    [InlineData(2_500, DebtMilestone.ThreeQuarter)]
    [InlineData(0, DebtMilestone.Complete)]
    public void Milestone_tiers_unlock_at_each_quarter(long currentBalanceMinor, DebtMilestone expected)
        => new DebtSummary(new Debt { OriginalPrincipalMinor = 10_000, CurrentBalanceMinor = currentBalanceMinor })
            .Milestone.Should().Be(expected);

    [Fact]
    public void An_unknown_principal_has_no_milestone_and_no_progress()
    {
        var summary = new DebtSummary(new Debt { OriginalPrincipalMinor = 0, CurrentBalanceMinor = 500 });
        summary.Milestone.Should().Be(DebtMilestone.None);
        summary.Progress.Should().BeNull();
        summary.PaidOffMinor.Should().Be(0);
    }
}
