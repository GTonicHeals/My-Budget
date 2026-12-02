using FluentAssertions;
using MyBudget.Features.Budgeting.Domain;

namespace MyBudget.Tests.Budgeting;

public class RecurringAllocationMathTests
{
    [Fact]
    public void ComputeAllocation_flat_wins_over_percentage()
    {
        var item = new RecurringTransaction
        {
            SavingsAccountId = 1, SavingsAllocationAmountMinor = 5_000, SavingsAllocationPercentage = 50,
        };
        item.ComputeAllocationMinor(100_000).Should().Be(5_000);
    }

    [Theory]
    [InlineData(250_000L, 100_000L)] // flat above income is clamped to income
    [InlineData(-10L, 0L)]           // negative flat is clamped to 0
    public void ComputeAllocation_clamps_to_income(long flat, long expected)
    {
        var item = new RecurringTransaction { SavingsAccountId = 1, SavingsAllocationAmountMinor = flat };
        item.ComputeAllocationMinor(100_000).Should().Be(expected);
    }

    [Fact]
    public void ComputeAllocation_percentage_above_100_clamps_to_income()
    {
        var item = new RecurringTransaction { SavingsAccountId = 1, SavingsAllocationPercentage = 150 };
        item.ComputeAllocationMinor(100_000).Should().Be(100_000);
    }

    [Theory]
    [InlineData(10, 10_000L)]
    [InlineData(100, 100_000L)]
    [InlineData(0, 0L)]
    public void ComputeAllocation_percentage_of_round_income(long pct, long expected)
    {
        var item = new RecurringTransaction { SavingsAccountId = 1, SavingsAllocationPercentage = pct };
        item.ComputeAllocationMinor(100_000).Should().Be(expected);
    }

    [Fact]
    public void ComputeAllocation_percentage_rounds_like_source()
    {
        // Source rounds half away from zero: 12.5% of 1001 = 125.125 -> 125; 0.5% of 1001 = 5.005 -> 5; 0.5% of 100 = 0.5 -> 1.
        new RecurringTransaction { SavingsAccountId = 1, SavingsAllocationPercentage = 12.5m }.ComputeAllocationMinor(1001).Should().Be(125);
        new RecurringTransaction { SavingsAccountId = 1, SavingsAllocationPercentage = 0.5m }.ComputeAllocationMinor(100).Should().Be(1);
        new RecurringTransaction { SavingsAccountId = 1, SavingsAllocationPercentage = 33.33m }.ComputeAllocationMinor(1001).Should().Be(334);
    }

    [Fact]
    public void ComputeAllocation_is_zero_without_goal_or_income_or_value()
    {
        new RecurringTransaction { SavingsAllocationPercentage = 50 }.ComputeAllocationMinor(100_000).Should().Be(0);
        new RecurringTransaction { SavingsAccountId = 1, SavingsAllocationPercentage = 50 }.ComputeAllocationMinor(0).Should().Be(0);
        new RecurringTransaction { SavingsAccountId = 1 }.ComputeAllocationMinor(100_000).Should().Be(0);
    }
}
