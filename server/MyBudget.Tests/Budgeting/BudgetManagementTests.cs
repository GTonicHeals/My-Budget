using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MyBudget.Features.Budgeting.Domain;
using MyBudget.Features.Budgeting.Services;
using MyBudget.Tests.Infrastructure;

namespace MyBudget.Tests.Budgeting;

public class BudgetManagementTests(SqliteInMemoryFixture fx) : IClassFixture<SqliteInMemoryFixture>
{
    private static readonly FixedTimeProvider Clock = new(new DateTimeOffset(2026, 6, 15, 12, 0, 0, TimeSpan.Zero));
    private BudgetingService Service() => new(fx, Clock);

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

    [Fact]
    public async Task Upsert_creates_then_updates_a_single_row()
    {
        const string user = "bm-upsert";
        var catId = await SeedCategoryAsync(user);

        await Service().UpsertBudgetAsync(user, catId, 2026, 5, 500m);
        await Service().UpsertBudgetAsync(user, catId, 2026, 5, 650m);

        await using var ctx = fx.NewContext();
        var budgets = await ctx.Budgets.Where(b => b.UserId == user && b.Year == 2026 && b.Month == 5).ToListAsync();
        budgets.Should().ContainSingle();
        budgets[0].LimitMinor.Should().Be(65000);
    }

    [Fact]
    public async Task Upsert_with_non_positive_limit_removes_the_cap()
    {
        const string user = "bm-clear";
        var catId = await SeedCategoryAsync(user);

        await Service().UpsertBudgetAsync(user, catId, 2026, 5, 300m);
        await Service().UpsertBudgetAsync(user, catId, 2026, 5, 0m);

        await using var ctx = fx.NewContext();
        (await ctx.Budgets.AnyAsync(b => b.UserId == user)).Should().BeFalse();
    }

    [Fact]
    public async Task Upsert_ignores_a_category_the_user_does_not_own()
    {
        var ownerCat = await SeedCategoryAsync("bm-owner");
        await using (var ctx = fx.NewContext())
        {
            ctx.Users.Add(TestData.User("bm-intruder"));
            await ctx.SaveChangesAsync();
        }

        await Service().UpsertBudgetAsync("bm-intruder", ownerCat, 2026, 5, 999m);

        await using var check = fx.NewContext();
        (await check.Budgets.AnyAsync(b => b.CategoryId == ownerCat)).Should().BeFalse("the intruder does not own that category");
    }

    [Fact]
    public async Task Default_cap_set_then_cleared_by_a_non_positive_amount()
    {
        const string user = "bm-default-set";
        var catId = await SeedCategoryAsync(user);

        await Service().SetCategoryDefaultAsync(user, catId, 500m, enableCarryOver: true);
        await using (var ctx = fx.NewContext())
        {
            var c = await ctx.Categories.SingleAsync(x => x.Id == catId);
            c.DefaultBudgetMinor.Should().Be(50000);
            c.DefaultBudgetCarryOver.Should().BeTrue();
        }

        await Service().SetCategoryDefaultAsync(user, catId, 0m, enableCarryOver: true);
        await using (var ctx = fx.NewContext())
        {
            var c = await ctx.Categories.SingleAsync(x => x.Id == catId);
            c.DefaultBudgetMinor.Should().Be(0);
            c.DefaultBudgetCarryOver.Should().BeFalse();
        }
    }

    [Fact]
    public async Task CopyPrevious_fills_unset_categories_from_last_month_without_overwriting()
    {
        const string user = "bm-copy";
        var groceries = await SeedCategoryAsync(user, "Groceries");
        var dining = await SeedCategoryAsync(user, "Dining");
        var fuel = await SeedCategoryAsync(user, "Fuel");
        await using (var ctx = fx.NewContext())
        {
            ctx.Budgets.AddRange(
                new Budget { UserId = user, CategoryId = groceries, Year = 2026, Month = 5, LimitMinor = 50000, EnableCarryOver = true },
                new Budget { UserId = user, CategoryId = dining, Year = 2026, Month = 5, LimitMinor = 20000 },
                new Budget { UserId = user, CategoryId = dining, Year = 2026, Month = 6, LimitMinor = 15000 });   // already set
            await ctx.SaveChangesAsync();
        }

        var copied = await Service().CopyPreviousMonthAsync(user, 2026, 6);

        copied.Should().Be(1);
        await using var check = fx.NewContext();
        var june = await check.Budgets.Where(b => b.UserId == user && b.Year == 2026 && b.Month == 6).ToListAsync();
        june.Single(b => b.CategoryId == groceries).LimitMinor.Should().Be(50000);
        june.Single(b => b.CategoryId == groceries).EnableCarryOver.Should().BeTrue();
        june.Single(b => b.CategoryId == dining).LimitMinor.Should().Be(15000);            // untouched
        june.Should().NotContain(b => b.CategoryId == fuel);
    }

    [Fact]
    public async Task CopyPrevious_wraps_the_year()
    {
        const string owner = "bm-copy-wrap";
        var cat = await SeedCategoryAsync(owner);
        await using (var ctx = fx.NewContext())
        {
            ctx.Budgets.Add(new Budget { UserId = owner, CategoryId = cat, Year = 2025, Month = 12, LimitMinor = 40000 });
            await ctx.SaveChangesAsync();
        }

        (await Service().CopyPreviousMonthAsync(owner, 2026, 1)).Should().Be(1);

        await using var check = fx.NewContext();
        (await check.Budgets.SingleAsync(b => b.UserId == owner && b.Year == 2026 && b.Month == 1))
            .LimitMinor.Should().Be(40000);
    }

    [Fact]
    public async Task CopyPrevious_leaves_a_pinned_default_in_charge()
    {
        const string user = "bm-copy-default";
        var rent = await SeedCategoryAsync(user, "Rent");
        await using (var ctx = fx.NewContext())
        {
            (await ctx.Categories.SingleAsync(c => c.Id == rent)).DefaultBudgetMinor = 50000;   // pinned $500
            ctx.Budgets.Add(new Budget { UserId = user, CategoryId = rent, Year = 2026, Month = 5, LimitMinor = 30000 });   // May override
            await ctx.SaveChangesAsync();
        }

        var copied = await Service().CopyPreviousMonthAsync(user, 2026, 6);

        copied.Should().Be(0, "June already shows the pinned $500 default; copying May's one-off $300 would silently override it");
        await using var check = fx.NewContext();
        (await check.Budgets.AnyAsync(b => b.UserId == user && b.Year == 2026 && b.Month == 6)).Should().BeFalse();
    }
}
