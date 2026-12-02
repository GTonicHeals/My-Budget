using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MyBudget.Features.Budgeting.Domain;
using MyBudget.Features.Budgeting.Dtos;
using MyBudget.Features.Budgeting.Services;
using MyBudget.Tests.Infrastructure;

namespace MyBudget.Tests.Budgeting;

public class BudgetMonthServiceTests(SqliteInMemoryFixture fx) : IClassFixture<SqliteInMemoryFixture>
{
    private BudgetMonthService Sut => new(fx);

    private async Task<int> SeedIncomeAsync(string user, long inflowMinor)
    {
        await using var ctx = fx.NewContext();
        if (!await ctx.Users.AnyAsync(u => u.Id == user))
            ctx.Users.Add(TestData.User(user));
        var cat = new Category { UserId = user, Name = "Salary", Kind = CategoryKind.Income };
        ctx.Categories.Add(cat);
        await ctx.SaveChangesAsync();
        if (inflowMinor != 0)
        {
            ctx.Transactions.Add(new Transaction
            {
                UserId = user, CategoryId = cat.Id, AmountMinor = inflowMinor, Date = new DateOnly(2026, 6, 5)
            });
            await ctx.SaveChangesAsync();
        }
        return cat.Id;
    }

    // Seeds an expense category (in a group) with optional spend + cap for 2026-06.
    private async Task<int> SeedCategoryAsync(
        string user, string name, BudgetGroup group, long spentMinor = 0, long budgetMinor = 0, bool carry = false)
    {
        await using var ctx = fx.NewContext();
        if (!await ctx.Users.AnyAsync(u => u.Id == user))
            ctx.Users.Add(TestData.User(user));
        var cat = new Category { UserId = user, Name = name, Kind = CategoryKind.Expense, Group = group };
        ctx.Categories.Add(cat);
        await ctx.SaveChangesAsync();
        if (spentMinor != 0)
            ctx.Transactions.Add(new Transaction
            {
                UserId = user, CategoryId = cat.Id, AmountMinor = spentMinor, Date = new DateOnly(2026, 6, 10)
            });
        if (budgetMinor != 0)
            ctx.Budgets.Add(new Budget
            {
                UserId = user, CategoryId = cat.Id, Year = 2026, Month = 6, LimitMinor = budgetMinor, EnableCarryOver = carry
            });
        await ctx.SaveChangesAsync();
        return cat.Id;
    }

    [Fact]
    public async Task GetMonth_computes_left_to_spend_and_net()
    {
        const string user = "bm-left";
        await SeedIncomeAsync(user, 590000);
        await SeedCategoryAsync(user, "Housing", BudgetGroup.Essentials, spentMinor: 145000, budgetMinor: 145000);
        await SeedCategoryAsync(user, "Dining out", BudgetGroup.Lifestyle, spentMinor: 31200, budgetMinor: 25000);

        var month = await Sut.GetMonthAsync(user, 2026, 6);

        month.IncomeMinor.Should().Be(590000);
        month.BudgetedMinor.Should().Be(170000);
        month.SpentMinor.Should().Be(176200);
        month.LeftToSpendMinor.Should().Be(-6200);
        month.NetMinor.Should().Be(413800);
    }

    [Fact]
    public async Task GetMonth_has_no_upcoming_income_until_recurring_exists()
    {
        const string user = "bm-upcoming-zero";
        await SeedIncomeAsync(user, 100000);

        (await Sut.GetMonthAsync(user, 2026, 6)).UpcomingIncomeMinor.Should().Be(0);
    }

    [Fact]
    public async Task GetMonth_counts_unbudgeted_spending_against_left_to_spend()
    {
        const string user = "bm-unbudgeted";
        await SeedCategoryAsync(user, "Groceries", BudgetGroup.Essentials, spentMinor: 20000, budgetMinor: 50000);
        await SeedCategoryAsync(user, "Gifts", BudgetGroup.Lifestyle, spentMinor: 8000);       // no cap
        await SeedCategoryAsync(user, "Hobbies", BudgetGroup.Lifestyle);                        // idle

        var month = await Sut.GetMonthAsync(user, 2026, 6);

        month.UnbudgetedSpentMinor.Should().Be(8000);
        month.LeftToSpendMinor.Should().Be(22000);
        var rows = month.Groups.SelectMany(g => g.Categories).ToList();
        rows.Single(r => r.Name == "Gifts").Status.Should().Be(BudgetStatus.Unbudgeted);
        rows.Single(r => r.Name == "Hobbies").Status.Should().Be(BudgetStatus.None);
        rows.Single(r => r.Name == "Groceries").Status.Should().Be(BudgetStatus.Good);
    }

    [Fact]
    public async Task GetMonth_falls_back_to_the_default_cap_when_no_month_row()
    {
        const string user = "bm-default";
        var catId = await SeedCategoryAsync(user, "Groceries", BudgetGroup.Essentials, spentMinor: 20000);
        await using (var ctx = fx.NewContext())
        {
            (await ctx.Categories.SingleAsync(c => c.Id == catId)).DefaultBudgetMinor = 50000;
            await ctx.SaveChangesAsync();
        }

        var month = await Sut.GetMonthAsync(user, 2026, 6);

        month.BudgetedMinor.Should().Be(50000);
        var row = month.Groups.SelectMany(g => g.Categories).Single(e => e.Name == "Groceries");
        row.BudgetMinor.Should().Be(50000);
        row.IsFromDefault.Should().BeTrue();
    }

    [Fact]
    public async Task GetMonth_prefers_an_explicit_cap_over_the_default_cap()
    {
        const string user = "bm-default-override";
        var catId = await SeedCategoryAsync(user, "Groceries", BudgetGroup.Essentials, budgetMinor: 70000);
        await using (var ctx = fx.NewContext())
        {
            (await ctx.Categories.SingleAsync(c => c.Id == catId)).DefaultBudgetMinor = 50000;
            await ctx.SaveChangesAsync();
        }

        (await Sut.GetMonthAsync(user, 2026, 6)).BudgetedMinor.Should().Be(70000);
    }

    [Fact]
    public async Task GetMonth_includes_carry_over_in_the_effective_budget_like_the_budgets_page()
    {
        const string user = "bm-carry";
        var catId = await SeedCategoryAsync(user, "Dining out", BudgetGroup.Lifestyle, spentMinor: 10000, budgetMinor: 20000, carry: true);
        // May: $200 capped, $120 spent, so +$80 rolls into June.
        await using (var ctx = fx.NewContext())
        {
            ctx.Budgets.Add(new Budget { UserId = user, CategoryId = catId, Year = 2026, Month = 5, LimitMinor = 20000, EnableCarryOver = true });
            ctx.Transactions.Add(new Transaction { UserId = user, CategoryId = catId, AmountMinor = 12000, Date = new DateOnly(2026, 5, 15) });
            await ctx.SaveChangesAsync();
        }

        var month = await Sut.GetMonthAsync(user, 2026, 6);

        var row = month.Groups.SelectMany(g => g.Categories).Single();
        row.TemplateMinor.Should().Be(20000);
        row.CarryOverMinor.Should().Be(8000);
        row.BudgetMinor.Should().Be(28000);
        row.LeftMinor.Should().Be(18000);
        month.BudgetedMinor.Should().Be(28000);
    }

    [Fact]
    public async Task GetMonth_groups_categories_and_flags_status()
    {
        const string user = "bm-groups";
        await SeedCategoryAsync(user, "Dining out", BudgetGroup.Lifestyle, spentMinor: 31200, budgetMinor: 25000);   // over
        await SeedCategoryAsync(user, "Emergency Fund", BudgetGroup.Goals, spentMinor: 40000, budgetMinor: 40000);   // exactly used
        await SeedCategoryAsync(user, "Groceries", BudgetGroup.Essentials, spentMinor: 45000, budgetMinor: 50000);   // 90% used

        var month = await Sut.GetMonthAsync(user, 2026, 6);

        Status(month, "Dining out").Should().Be(BudgetStatus.Over);
        Status(month, "Emergency Fund").Should().Be(BudgetStatus.Warn);
        Status(month, "Groceries").Should().Be(BudgetStatus.Warn);
        month.Groups.Select(g => g.Group).Should().ContainInOrder(BudgetGroup.Essentials, BudgetGroup.Lifestyle, BudgetGroup.Goals);
    }

    private static BudgetStatus Status(BudgetMonth month, string name) =>
        month.Groups.SelectMany(g => g.Categories).Single(c => c.Name == name).Status;
}
