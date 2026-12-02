using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MyBudget.Tests.Infrastructure;
using MyBudget.Features.Budgeting.Domain;
using MyBudget.Features.Budgeting.Services;

namespace MyBudget.Tests.Budgeting;

public class CarryOverPlanReportTests(SqliteInMemoryFixture fx) : IClassFixture<SqliteInMemoryFixture>
{
    private static readonly FixedTimeProvider Clock = new(new DateTimeOffset(2026, 11, 14, 12, 0, 0, TimeSpan.Zero));

    private async Task<int> SeedCategoryAsync(string user, string name = "Groceries")
    {
        await using var ctx = fx.NewContext();
        if (!await ctx.Users.AnyAsync(u => u.Id == user))
            ctx.Users.Add(TestData.User(user));
        var cat = new Category { UserId = user, Name = name, Kind = CategoryKind.Expense };
        ctx.Categories.Add(cat);
        await ctx.SaveChangesAsync();
        return cat.Id;
    }

    private async Task AddBudgetAsync(string user, int catId, int year, int month, long limitMinor, bool carryOver)
    {
        await using var ctx = fx.NewContext();
        ctx.Budgets.Add(new Budget
        {
            UserId = user, CategoryId = catId, Year = year, Month = month,
            LimitMinor = limitMinor, EnableCarryOver = carryOver,
        });
        await ctx.SaveChangesAsync();
    }

    private async Task AddSpendAsync(string user, int catId, DateOnly date, long amountMinor)
    {
        await using var ctx = fx.NewContext();
        ctx.Transactions.Add(new Transaction
        {
            UserId = user, CategoryId = catId, AmountMinor = amountMinor,
            Date = date, Type = TransactionType.Standard,
        });
        await ctx.SaveChangesAsync();
    }

    private async Task AddPlanAsync(string user, int catId, CarryOverMode mode, int startYear, int startMonth,
        params (int Year, int Month, CarryMonthTreatment T)[] months)
    {
        await using var ctx = fx.NewContext();
        var plan = new CarryOverPlan
        {
            UserId = user, CategoryId = catId, Mode = mode, StartYear = startYear, StartMonth = startMonth,
        };
        foreach (var m in months)
            plan.Months.Add(new CarryOverPlanMonth { Year = m.Year, Month = m.Month, Treatment = m.T });
        ctx.CarryOverPlans.Add(plan);
        await ctx.SaveChangesAsync();
    }

    private async Task<long> CarryAsync(string user, int cat, int year, int month) =>
        (await new BudgetingService(fx, Clock).GetMonthlyReportAsync(user, year, month))
            .Single(r => r.CategoryId == cat).CarryOverMinor;

    [Fact]
    public async Task No_plan_keeps_legacy_amount()
    {
        const string user = "plan-none";
        var cat = await SeedCategoryAsync(user);
        await AddBudgetAsync(user, cat, 2026, 1, 10_000, true);
        await AddBudgetAsync(user, cat, 2026, 2, 10_000, true);
        await AddBudgetAsync(user, cat, 2026, 3, 10_000, true);
        await AddSpendAsync(user, cat, new DateOnly(2026, 1, 10), 6_000);
        await AddSpendAsync(user, cat, new DateOnly(2026, 2, 10), 9_000);

        var before = await CarryAsync(user, cat, 2026, 3);
        before.Should().Be(5_000);
        (await CarryAsync(user, cat, 2026, 3)).Should().Be(before);
    }

    [Fact]
    public async Task Japan_month_left_out_by_pick()
    {
        const string user = "plan-japan";
        var cat = await SeedCategoryAsync(user);
        await AddBudgetAsync(user, cat, 2026, 9, 40_000, true);
        await AddBudgetAsync(user, cat, 2026, 10, 10_000, true);
        await AddBudgetAsync(user, cat, 2026, 11, 10_000, true);
        await AddSpendAsync(user, cat, new DateOnly(2026, 10, 5), 2_000);
        await AddPlanAsync(user, cat, CarryOverMode.Pick, 2026, 11,
            (2026, 10, CarryMonthTreatment.Count), (2026, 9, CarryMonthTreatment.Ignore));

        (await CarryAsync(user, cat, 2026, 11)).Should().Be(8_000);
    }

    [Fact]
    public async Task Fresh_plan_then_next_month_counts_start_month()
    {
        const string user = "plan-fresh";
        var cat = await SeedCategoryAsync(user);
        await AddBudgetAsync(user, cat, 2026, 9, 40_000, true);
        await AddBudgetAsync(user, cat, 2026, 11, 10_000, true);
        await AddBudgetAsync(user, cat, 2026, 12, 10_000, true);
        await AddSpendAsync(user, cat, new DateOnly(2026, 11, 5), 3_000);
        await AddPlanAsync(user, cat, CarryOverMode.Fresh, 2026, 11);

        (await CarryAsync(user, cat, 2026, 11)).Should().Be(0);
        (await CarryAsync(user, cat, 2026, 12)).Should().Be(7_000);
    }
}
