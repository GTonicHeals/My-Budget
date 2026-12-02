using FluentAssertions;
using MyBudget.Tests.Infrastructure;
using MyBudget.Features.Budgeting.Domain;
using MyBudget.Features.Budgeting.Services;

namespace MyBudget.Tests.Budgeting;

/// <summary>
/// Reports aggregation (<see cref="SpendingAnalysisService.AnalyseAsync"/>): category trend vs baseline,
/// the spending definition (no income/transfers/savings-funded/other users), merchant grouping, weekday
/// averages, and the month-to-date pace projection. Every test pins <c>asOf</c> so it never drifts.
/// </summary>
public class SpendingAnalysisServiceTests(SqliteInMemoryFixture fx) : IClassFixture<SqliteInMemoryFixture>
{
    private static readonly DateOnly AsOf = new(2026, 5, 20); // a Wednesday; May has 31 days

    private async Task<(int food, int fun, int salary)> SeedAsync(string user)
    {
        await using var ctx = fx.NewContext();
        ctx.Users.Add(TestData.User(user));
        var food = new Category { UserId = user, Name = "Food", Kind = CategoryKind.Expense };
        var fun = new Category { UserId = user, Name = "Fun", Kind = CategoryKind.Expense, Group = BudgetGroup.Lifestyle };
        var salary = new Category { UserId = user, Name = "Salary", Kind = CategoryKind.Income };
        ctx.Categories.AddRange(food, fun, salary);
        await ctx.SaveChangesAsync();
        return (food.Id, fun.Id, salary.Id);
    }

    private async Task AddAsync(params Transaction[] rows)
    {
        await using var ctx = fx.NewContext();
        ctx.Transactions.AddRange(rows);
        await ctx.SaveChangesAsync();
    }

    private static Transaction Row(string user, int cat, long minor, DateOnly date, string? merchant = null,
        string? desc = null, TransactionType type = TransactionType.Standard) => new()
        {
            UserId = user, CategoryId = cat, AmountMinor = minor, Currency = "CAD", Date = date,
            Merchant = merchant, Description = desc, Type = type,
        };

    private Task<MyBudget.Features.Budgeting.Dtos.SpendingAnalysis> Analyse(string user, int months = 3, DateOnly? asOf = null) =>
        new SpendingAnalysisService(fx).AnalyseAsync(user, months, asOf ?? AsOf, []);

    [Fact]
    public async Task Category_last_month_baseline_and_change()
    {
        const string u = "sa-cat";
        var (food, _, _) = await SeedAsync(u);
        await AddAsync(
            Row(u, food, 10_000, new(2026, 1, 10)), Row(u, food, 10_000, new(2026, 2, 10)),
            Row(u, food, 10_000, new(2026, 3, 10)), Row(u, food, 16_000, new(2026, 4, 10)));

        var a = await Analyse(u);

        var c = a.Categories.Should().ContainSingle().Subject;
        c.LastMonthMinor.Should().Be(16_000);
        c.BaselineMinor.Should().Be(10_000);
        c.ChangePct.Should().Be(60);
        a.BaselineReady.Should().BeTrue();
        c.MonthlyMinor.Should().Equal(10_000, 16_000, 0); // Mar, Apr, May
        c.TotalMinor.Should().Be(26_000);
        c.SharePct.Should().Be(100);
        a.Trend.Should().HaveCount(3);
        a.Insights.Should().Contain(i => i.Kind == "CategorySpike" && i.CategoryId == food);
    }

    [Fact]
    public async Task Excludes_income_transfers_and_other_users()
    {
        const string u = "sa-excl", other = "sa-excl-other";
        var (food, _, salary) = await SeedAsync(u);
        var (otherFood, _, _) = await SeedAsync(other);
        await AddAsync(
            Row(u, food, 1_000, new(2026, 5, 2)),
            Row(u, salary, 50_000, new(2026, 5, 1)),
            Row(u, food, 7_000, new(2026, 5, 3), type: TransactionType.Transfer),
            Row(other, otherFood, 99_000, new(2026, 5, 5)));

        var a = await Analyse(u);

        a.Summary.SpentMinor.Should().Be(1_000);
        a.Summary.IncomeMinor.Should().Be(50_000);
        a.Categories.Should().ContainSingle().Which.TotalMinor.Should().Be(1_000);
    }

    [Fact]
    public async Task Merchants_group_case_insensitively_with_description_fallback()
    {
        const string u = "sa-merch";
        var (food, fun, _) = await SeedAsync(u);
        await AddAsync(
            Row(u, food, 4_000, new(2026, 5, 2), merchant: "Costco"),
            Row(u, food, 6_000, new(2026, 5, 9), merchant: " costco "),
            Row(u, fun, 1_500, new(2026, 5, 3), desc: "Cinema"),
            Row(u, fun, 999, new(2026, 5, 4)));

        var a = await Analyse(u);

        a.Merchants.Should().HaveCount(2);
        var costco = a.Merchants[0];
        costco.Name.Should().BeEquivalentTo("costco");
        costco.Count.Should().Be(2);
        costco.TotalMinor.Should().Be(10_000);
        costco.AvgMinor.Should().Be(5_000);
        costco.TopCategory.Should().Be("Food");
        a.Merchants[1].Name.Should().Be("Cinema");
    }

    [Fact]
    public async Task Weekday_average_spreads_over_every_such_day_in_window()
    {
        const string u = "sa-wday";
        var (food, _, _) = await SeedAsync(u);
        // Two Mondays; the Mar 1–May 20 window holds 12 Mondays → 2,400 / 12 = 200.
        await AddAsync(Row(u, food, 1_200, new(2026, 5, 11)), Row(u, food, 1_200, new(2026, 5, 18)));

        var a = await Analyse(u);

        a.WeekdayAvgMinor.Should().HaveCount(7);
        a.WeekdayAvgMinor[0].Should().Be(200);
        a.WeekdayAvgMinor.Skip(1).Should().OnlyContain(v => v == 0);
    }

    private async Task BudgetAsync(string u, int cat, long limit)
    {
        await using var ctx = fx.NewContext();
        ctx.Budgets.Add(new Budget { UserId = u, CategoryId = cat, Year = 2026, Month = 5, LimitMinor = limit });
        await ctx.SaveChangesAsync();
    }

    [Fact]
    public async Task Pace_adds_the_usual_rest_of_month_from_history_and_flags_risk()
    {
        const string u = "sa-pace";
        var (food, _, _) = await SeedAsync(u);
        // Feb–Apr: $30 on the 5th and $30 on the 25th → the usual spend after day 20 is $30.
        foreach (var m in new[] { 2, 3, 4 })
            await AddAsync(Row(u, food, 3_000, new(2026, m, 5)), Row(u, food, 3_000, new(2026, m, 25)));
        await AddAsync(Row(u, food, 3_000, new(2026, 5, 5)));
        await BudgetAsync(u, food, 5_000);

        var a = await Analyse(u);

        a.Pace.DayOfMonth.Should().Be(20);
        a.Pace.DaysInMonth.Should().Be(31);
        a.Pace.SpentMinor.Should().Be(3_000);
        a.Pace.ProjectedMinor.Should().Be(6_000);
        a.Pace.UsualMinor.Should().Be(6_000);
        a.Pace.BudgetedMinor.Should().Be(5_000);
        var p = a.Pace.Categories.Should().ContainSingle().Subject;
        p.Status.Should().Be("AtRisk");
        p.ProjectedMinor.Should().Be(6_000);
        a.Insights.Should().Contain(i => i.Kind == "BudgetAtRisk");
    }

    [Fact]
    public async Task Lump_sum_without_history_is_not_extrapolated()
    {
        const string u = "sa-lump";
        var (food, _, _) = await SeedAsync(u);
        await AddAsync(Row(u, food, 150_000, new(2026, 5, 1)));
        await BudgetAsync(u, food, 150_000);

        var a = await Analyse(u);

        a.Pace.ProjectedMinor.Should().Be(150_000);
        // Paid in full with nothing more projected (a fixed bill like rent): on track, not "at limit".
        a.Pace.Categories.Single().Status.Should().Be("OnTrack");
    }

    [Fact]
    public async Task Frequent_spend_without_history_extrapolates_linearly()
    {
        const string u = "sa-linear";
        var (food, _, _) = await SeedAsync(u);
        await AddAsync(
            Row(u, food, 500, new(2026, 5, 2)), Row(u, food, 500, new(2026, 5, 8)),
            Row(u, food, 500, new(2026, 5, 14)), Row(u, food, 500, new(2026, 5, 19)));

        var a = await Analyse(u);

        a.Pace.ProjectedMinor.Should().Be(3_100); // 2,000 × 31 / 20
    }

    [Fact]
    public async Task Early_month_projection_uses_history()
    {
        const string u = "sa-early";
        var (food, _, _) = await SeedAsync(u);
        await AddAsync(
            Row(u, food, 9_000, new(2026, 2, 10)), Row(u, food, 9_000, new(2026, 3, 10)),
            Row(u, food, 9_000, new(2026, 4, 10)), Row(u, food, 1_000, new(2026, 5, 2)));

        var a = await Analyse(u, asOf: new DateOnly(2026, 5, 3));

        a.Pace.UsualMinor.Should().Be(9_000);
        a.Pace.ProjectedMinor.Should().Be(10_000); // 1,000 so far + the usual 9,000 after the 3rd
    }

    [Fact]
    public async Task Empty_history_returns_zeroed_analysis()
    {
        const string u = "sa-empty";
        await SeedAsync(u);

        var a = await Analyse(u, months: 6);

        a.Summary.Should().Be(new MyBudget.Features.Budgeting.Dtos.SpendSummary(0, 0, 0, 0, null, 0));
        a.Trend.Should().HaveCount(6);
        a.Categories.Should().BeEmpty();
        a.Merchants.Should().BeEmpty();
        a.WeekdayAvgMinor.Should().Equal(0, 0, 0, 0, 0, 0, 0);
        a.Insights.Should().BeEmpty();
        a.Pace.ProjectedMinor.Should().Be(0);
        a.Pace.UsualMinor.Should().BeNull();
    }

    [Fact]
    public async Task Avg_per_month_skips_months_before_history_starts_and_needs_enough_of_them()
    {
        const string u = "sa-avg-thin";
        var (food, _, _) = await SeedAsync(u);
        // One complete month (March) of history in a 6-month window, plus May-to-date.
        await AddAsync(Row(u, food, 12_000, new(2026, 3, 2)), Row(u, food, 240_000, new(2026, 5, 1)));

        var a = await Analyse(u, months: 6);

        a.Summary.AvgMonths.Should().Be(2);                  // Mar (full) + Apr (a real $0 month)
        a.Summary.AvgMonthlySpendMinor.Should().Be(6_000);
    }

    [Fact]
    public async Task Avg_per_month_is_null_with_fewer_than_two_full_months()
    {
        const string u = "sa-avg-one";
        var (food, _, _) = await SeedAsync(u);
        await AddAsync(Row(u, food, 12_000, new(2026, 4, 3)), Row(u, food, 240_000, new(2026, 5, 1)));

        var a = await Analyse(u, months: 6);

        a.Summary.AvgMonths.Should().Be(1);
        a.Summary.AvgMonthlySpendMinor.Should().BeNull();   // 1 full month < MinAvgHistoryMonths
    }

    [Fact]
    public async Task Avg_per_month_skips_a_partial_first_month()
    {
        const string u = "sa-avg-partial";
        var (food, _, _) = await SeedAsync(u);
        // Tracking began Feb 20 (a partial month): only Mar + Apr are full months of history.
        await AddAsync(Row(u, food, 1_000, new(2026, 2, 20)), Row(u, food, 10_000, new(2026, 3, 5)),
            Row(u, food, 20_000, new(2026, 4, 5)));

        var a = await Analyse(u, months: 6);

        a.Summary.AvgMonths.Should().Be(2);
        a.Summary.AvgMonthlySpendMinor.Should().Be(15_000);
    }

    [Fact]
    public async Task Avg_per_month_averages_only_the_full_months_since_history_began()
    {
        const string u = "sa-avg";
        var (food, _, _) = await SeedAsync(u);
        // History starts in February: Feb $100, Mar $0 (a real quiet month), Apr $200. Dec/Jan predate it.
        await AddAsync(Row(u, food, 10_000, new(2026, 2, 3)), Row(u, food, 20_000, new(2026, 4, 3)),
            Row(u, food, 5_000, new(2026, 5, 3)));

        var a = await Analyse(u, months: 6);

        a.Summary.AvgMonths.Should().Be(3);                    // Feb, Mar, Apr
        a.Summary.AvgMonthlySpendMinor.Should().Be(10_000);    // 30,000 / 3
    }

    [Fact]
    public async Task Usual_and_category_baseline_need_three_prior_months_of_spending()
    {
        const string u = "sa-usual-thin";
        var (food, _, _) = await SeedAsync(u);
        await AddAsync(Row(u, food, 4_000, new(2026, 3, 10)), Row(u, food, 12_000, new(2026, 4, 10)),
            Row(u, food, 2_000, new(2026, 5, 10)));

        var a = await Analyse(u);

        a.Pace.UsualMinor.Should().BeNull();
        a.BaselineReady.Should().BeFalse();
        var c = a.Categories.Single();
        c.BaselineMinor.Should().Be(0);
        c.ChangePct.Should().BeNull();
        a.Insights.Should().NotContain(i => i.Kind == "CategorySpike" || i.Kind == "CategoryDrop");
    }

    [Fact]
    public async Task Thin_history_still_projects_repeat_spending_forward_linearly()
    {
        const string u = "sa-thin-linear";
        var (food, fun, _) = await SeedAsync(u);
        // One prior month of history only (too thin to trust as "the usual rest of month").
        await AddAsync(Row(u, food, 1_000, new(2026, 4, 5)));
        // May-to-date: two grocery runs (repeat spend) and a one-off lump in Fun.
        await AddAsync(Row(u, food, 1_000, new(2026, 5, 4)), Row(u, food, 1_000, new(2026, 5, 15)),
            Row(u, fun, 50_000, new(2026, 5, 1)));

        var a = await Analyse(u);

        a.Pace.SpentMinor.Should().Be(52_000);
        a.Pace.ProjectedMinor.Should().Be(3_100 + 50_000); // food 2,000 × 31 / 20; the lump adds nothing
    }

    [Fact]
    public async Task Lump_sum_exactly_at_budget_is_on_track_and_overspend_is_over()
    {
        const string u = "sa-atlimit";
        var (food, fun, _) = await SeedAsync(u);
        await AddAsync(Row(u, food, 5_000, new(2026, 5, 2)), Row(u, fun, 6_000, new(2026, 5, 2)));
        await BudgetAsync(u, food, 5_000);
        await BudgetAsync(u, fun, 5_000);

        var a = await Analyse(u);

        // A single lump sum that exactly uses the cap (think rent) projects nothing more: on track, no nag.
        a.Pace.Categories.Single(p => p.CategoryId == food).Status.Should().Be("OnTrack");
        a.Pace.Categories.Single(p => p.CategoryId == fun).Status.Should().Be("Over");
        a.Insights.Should().NotContain(i => i.Kind == "BudgetAtLimit");
    }

    [Fact]
    public async Task At_limit_repeat_spending_raises_an_insight()
    {
        const string u = "sa-atlimit-ins";
        var (food, _, _) = await SeedAsync(u);
        await AddAsync(Row(u, food, 2_500, new(2026, 5, 4)), Row(u, food, 2_500, new(2026, 5, 15)));
        await BudgetAsync(u, food, 5_000);

        var a = await Analyse(u);

        var p = a.Pace.Categories.Single();
        p.Status.Should().Be("AtLimit");
        p.ProjectedMinor.Should().BeGreaterThan(5_000);
        a.Insights.Should().Contain(i => i.Kind == "BudgetAtLimit" && i.CategoryId == food
            && i.AmountMinor == p.ProjectedMinor - p.BudgetMinor);
    }

    [Fact]
    public async Task Split_lump_sum_paid_on_consecutive_days_is_not_extrapolated()
    {
        const string u = "sa-split-lump";
        var (food, _, _) = await SeedAsync(u);
        await AddAsync(Row(u, food, 75_000, new(2026, 5, 1)), Row(u, food, 75_000, new(2026, 5, 2)));
        await BudgetAsync(u, food, 150_000);

        var a = await Analyse(u);

        a.Pace.ProjectedMinor.Should().Be(150_000);
        a.Pace.Categories.Single().Status.Should().Be("OnTrack");
    }

    [Fact]
    public async Task Category_at_budget_on_the_last_day_is_on_track()
    {
        const string u = "sa-atlimit-last";
        var (food, _, _) = await SeedAsync(u);
        await AddAsync(Row(u, food, 5_000, new(2026, 5, 2)));
        await BudgetAsync(u, food, 5_000);

        var a = await Analyse(u, asOf: new DateOnly(2026, 5, 31));

        a.Pace.Categories.Single().Status.Should().Be("OnTrack");
    }
}
