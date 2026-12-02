using FluentAssertions;
using MyBudget.Features.Budgeting.Domain;
using MyBudget.Features.Budgeting.Services;

namespace MyBudget.Tests.Budgeting;

public class CarryOverMathTests
{
    private static int Idx(int year, int month) => year * 12 + (month - 1);

    private static Func<int, MonthFacts> Facts(params (int Index, MonthFacts F)[] items)
    {
        var map = items.ToDictionary(i => i.Index, i => i.F);
        return i => map.GetValueOrDefault(i, new MonthFacts(null, null, 0));
    }

    private static readonly IReadOnlyDictionary<int, CarryMonthTreatment> NoPicks =
        new Dictionary<int, CarryMonthTreatment>();

    [Fact]
    public void Fresh_plan_counts_nothing_before_start()
    {
        var facts = Facts((Idx(2026, 10), new MonthFacts(10_000, true, 2_000)));
        CarryOverMath.PlanCarry(NoPicks, Idx(2026, 11), Idx(2026, 11), 0, false, facts).Should().Be(0);
    }

    [Fact]
    public void Count_pick_adds_leftover()
    {
        var picks = new Dictionary<int, CarryMonthTreatment> { [Idx(2026, 10)] = CarryMonthTreatment.Count };
        var facts = Facts((Idx(2026, 10), new MonthFacts(10_000, true, 2_000)));
        CarryOverMath.PlanCarry(picks, Idx(2026, 11), Idx(2026, 11), 0, false, facts).Should().Be(8_000);
    }

    [Fact]
    public void Ignore_pick_adds_zero()
    {
        var picks = new Dictionary<int, CarryMonthTreatment> { [Idx(2026, 9)] = CarryMonthTreatment.Ignore };
        var facts = Facts((Idx(2026, 9), new MonthFacts(40_000, true, 0)));
        CarryOverMath.PlanCarry(picks, Idx(2026, 11), Idx(2026, 11), 0, false, facts).Should().Be(0);
    }

    [Fact]
    public void Count_pick_without_budget_goes_negative()
    {
        var picks = new Dictionary<int, CarryMonthTreatment> { [Idx(2026, 10)] = CarryMonthTreatment.Count };
        var facts = Facts((Idx(2026, 10), new MonthFacts(null, null, 21_000)));
        CarryOverMath.PlanCarry(picks, Idx(2026, 11), Idx(2026, 11), 0, false, facts).Should().Be(-21_000);
    }

    [Fact]
    public void Auto_month_without_budget_is_ignored()
    {
        var facts = Facts((Idx(2026, 11), new MonthFacts(null, null, 5_000)));
        CarryOverMath.PlanCarry(NoPicks, Idx(2026, 11), Idx(2026, 12), 0, false, facts).Should().Be(0);
    }

    [Fact]
    public void Auto_month_with_carry_off_is_ignored()
    {
        var facts = Facts((Idx(2026, 11), new MonthFacts(10_000, false, 3_000)));
        CarryOverMath.PlanCarry(NoPicks, Idx(2026, 11), Idx(2026, 12), 0, false, facts).Should().Be(0);
    }

    [Fact]
    public void Auto_month_from_default_with_default_carry_counts()
    {
        var facts = Facts((Idx(2026, 11), new MonthFacts(null, null, 3_000)));
        CarryOverMath.PlanCarry(NoPicks, Idx(2026, 11), Idx(2026, 12), 10_000, true, facts).Should().Be(7_000);
    }

    [Fact]
    public void Viewed_before_start_sums_only_picks_before_viewed()
    {
        var picks = new Dictionary<int, CarryMonthTreatment>
        {
            [Idx(2026, 8)] = CarryMonthTreatment.Count,
            [Idx(2026, 10)] = CarryMonthTreatment.Count,
            [Idx(2026, 9)] = CarryMonthTreatment.Ignore,
        };
        var facts = Facts(
            (Idx(2026, 8), new MonthFacts(10_000, true, 3_000)),
            (Idx(2026, 9), new MonthFacts(10_000, true, 0)),
            (Idx(2026, 10), new MonthFacts(10_000, true, 0)));
        // viewed Oct, start Nov: Aug counts (+7000), Sep ignored, Oct (the viewed month itself) is not before it.
        CarryOverMath.PlanCarry(picks, Idx(2026, 11), Idx(2026, 10), 0, false, facts).Should().Be(7_000);
    }

    [Fact]
    public void Plan_months_cross_year_boundary()
    {
        var facts = Facts(
            (Idx(2026, 12), new MonthFacts(10_000, true, 4_000)),
            (Idx(2027, 1), new MonthFacts(10_000, true, 1_000)));
        CarryOverMath.PlanCarry(NoPicks, Idx(2026, 12), Idx(2027, 2), 0, false, facts).Should().Be(15_000);
    }
}
