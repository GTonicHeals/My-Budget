using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MyBudget.Features.Budgeting.Domain;
using MyBudget.Features.Budgeting.Services;
using MyBudget.Tests.Infrastructure;

namespace MyBudget.Tests.Budgeting;

/// <summary>
/// The weekly-view fields on the monthly report. The clock is pinned to Wed 14 Oct 2026, so "this week" is
/// Mon 12 – Sun 18 Oct and there are 20 days from the week start to month end.
/// </summary>
public class WeeklyBudgetReportTests(SqliteInMemoryFixture fx) : IClassFixture<SqliteInMemoryFixture>
{
    private static readonly FixedTimeProvider Clock = new(new DateTimeOffset(2026, 10, 14, 12, 0, 0, TimeSpan.Zero));

    private BudgetingService Service() => new(fx, Clock);

    private async Task<int> SeedCategoryAsync(string user, string name, bool showWeekly, long budgetMinor = 0)
    {
        await using var ctx = fx.NewContext();
        if (!await ctx.Users.AnyAsync(u => u.Id == user))
            ctx.Users.Add(TestData.User(user));
        var cat = new Category { UserId = user, Name = name, Kind = CategoryKind.Expense, ShowWeekly = showWeekly };
        ctx.Categories.Add(cat);
        await ctx.SaveChangesAsync();
        if (budgetMinor > 0)
        {
            ctx.Budgets.Add(new Budget { UserId = user, CategoryId = cat.Id, Year = 2026, Month = 10, LimitMinor = budgetMinor });
            await ctx.SaveChangesAsync();
        }
        return cat.Id;
    }

    private async Task AddSpendAsync(string user, int catId, int day, long amountMinor,
        TransactionType type = TransactionType.Standard)
    {
        await using var ctx = fx.NewContext();
        ctx.Transactions.Add(new Transaction
        {
            UserId = user, CategoryId = catId, AmountMinor = amountMinor, Date = new DateOnly(2026, 10, day), Type = type,
        });
        await ctx.SaveChangesAsync();
    }

    [Fact]
    public async Task Week_spend_counts_only_this_weeks_standard_expenses_in_the_category()
    {
        const string user = "wk-spend";
        var groceries = await SeedCategoryAsync(user, "Groceries", showWeekly: true, budgetMinor: 70_000);
        var dining = await SeedCategoryAsync(user, "Dining", showWeekly: false);

        await AddSpendAsync(user, groceries, 12, 1_000);                                // week start: counts
        await AddSpendAsync(user, groceries, 13, 3_000);                                // counts
        await AddSpendAsync(user, groceries, 11, 2_000);                                // last week
        await AddSpendAsync(user, groceries, 14, 5_000, TransactionType.Transfer);      // transfer: never spend
        await AddSpendAsync(user, dining, 14, 800);                                     // other category

        var row = (await Service().GetMonthlyReportAsync(user, 2026, 10)).Single(r => r.CategoryId == groceries);

        row.ShowWeekly.Should().BeTrue();
        row.SpentMinor.Should().Be(6_000);
        row.WeekSpentMinor.Should().Be(4_000);
        row.PerWeekMinor.Should().Be(15_806);                       // $700 × 7 / 31
        row.WeekAllowanceMinor.Should().Be(23_800);                 // ($700 − $20 before Mon) × 7 / 20
        row.WeekStartLeftMinor.Should().Be(68_000);                 // what the allowance spreads…
        row.WeekStartDaysLeft.Should().Be(20);                      // …over these days
        row.AheadOfPace.Should().BeFalse();                         // $40 of $238 by Wed: on pace
    }

    [Fact]
    public async Task Weekly_fields_are_empty_when_the_category_has_weekly_view_off()
    {
        const string user = "wk-off";
        var cat = await SeedCategoryAsync(user, "Fuel", showWeekly: false, budgetMinor: 20_000);
        await AddSpendAsync(user, cat, 13, 1_000);

        var row = (await Service().GetMonthlyReportAsync(user, 2026, 10)).Single(r => r.CategoryId == cat);

        row.ShowWeekly.Should().BeFalse();
        row.PerWeekMinor.Should().BeNull();
        row.WeekAllowanceMinor.Should().BeNull();
        row.AheadOfPace.Should().BeNull();
    }

    [Fact]
    public async Task Weekly_fields_are_empty_for_a_category_with_no_cap()
    {
        const string user = "wk-nocap";
        var cat = await SeedCategoryAsync(user, "Groceries", showWeekly: true);

        var row = (await Service().GetMonthlyReportAsync(user, 2026, 10)).Single(r => r.CategoryId == cat);

        row.ShowWeekly.Should().BeTrue();
        row.PerWeekMinor.Should().BeNull();
        row.WeekAllowanceMinor.Should().BeNull();
        row.AheadOfPace.Should().BeNull();
    }

    [Fact]
    public async Task Weekly_fields_are_empty_outside_the_current_month()
    {
        const string user = "wk-past";
        var cat = await SeedCategoryAsync(user, "Groceries", showWeekly: true);
        await using (var ctx = fx.NewContext())
        {
            ctx.Budgets.Add(new Budget { UserId = user, CategoryId = cat, Year = 2026, Month = 9, LimitMinor = 50_000 });
            await ctx.SaveChangesAsync();
        }

        var row = (await Service().GetMonthlyReportAsync(user, 2026, 9)).Single(r => r.CategoryId == cat);

        row.LimitMinor.Should().Be(50_000);
        row.PerWeekMinor.Should().BeNull();
        row.WeekAllowanceMinor.Should().BeNull();
        row.WeekSpentMinor.Should().Be(0);
    }

    [Fact]
    public async Task Fast_spending_this_week_flags_ahead_of_pace()
    {
        const string user = "wk-pace";
        var cat = await SeedCategoryAsync(user, "Groceries", showWeekly: true, budgetMinor: 70_000);
        await AddSpendAsync(user, cat, 13, 15_000);   // $150 of a $245 week by Wed (61% at 3/7 of the week)

        var row = (await Service().GetMonthlyReportAsync(user, 2026, 10)).Single(r => r.CategoryId == cat);

        row.WeekAllowanceMinor.Should().Be(24_500);
        row.AheadOfPace.Should().BeTrue();
    }

    [Fact]
    public async Task Earlier_overspend_shrinks_the_week_but_shows_no_pace_badge_without_week_spend()
    {
        const string user = "wk-pace-none";
        var cat = await SeedCategoryAsync(user, "Groceries", showWeekly: true, budgetMinor: 10_000);
        await AddSpendAsync(user, cat, 3, 6_000);   // 60% of the month's cap gone before this week

        var row = (await Service().GetMonthlyReportAsync(user, 2026, 10)).Single(r => r.CategoryId == cat);

        row.WeekAllowanceMinor.Should().Be(1_400);  // $40 left × 7 / 20
        row.WeekStartLeftMinor.Should().Be(4_000);
        row.AheadOfPace.Should().BeNull();
    }
}
