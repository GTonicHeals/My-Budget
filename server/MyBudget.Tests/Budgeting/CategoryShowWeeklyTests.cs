using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MyBudget.Data;
using MyBudget.Features.Budgeting.Domain;
using MyBudget.Features.Budgeting.Services;
using MyBudget.Tests.Infrastructure;

namespace MyBudget.Tests.Budgeting;

/// <summary>The per-category "Show weekly" opt-in that drives the Budgets page weekly line.</summary>
public class CategoryShowWeeklyTests(SqliteInMemoryFixture fx) : IClassFixture<SqliteInMemoryFixture>
{
    private async Task<string> NewUserAsync(string id)
    {
        await using var ctx = fx.NewContext();
        ctx.Users.Add(new AppUser { Id = id, UserName = id, NormalizedUserName = id.ToUpperInvariant() });
        await ctx.SaveChangesAsync();
        return id;
    }

    private async Task<Category> ReloadAsync(int id)
    {
        await using var ctx = fx.NewContext();
        return await ctx.Categories.SingleAsync(c => c.Id == id);
    }

    [Fact]
    public async Task Create_persists_ShowWeekly_for_an_expense_category()
    {
        var user = await NewUserAsync("sw-create");
        var created = await new CategoryService(fx).CreateAsync(user, "Coffee", CategoryKind.Expense, null, showWeekly: true);

        (await ReloadAsync(created.Id)).ShowWeekly.Should().BeTrue();
    }

    [Fact]
    public async Task Create_ignores_ShowWeekly_for_income()
    {
        var user = await NewUserAsync("sw-income");
        var created = await new CategoryService(fx).CreateAsync(user, "Bonus", CategoryKind.Income, null, showWeekly: true);

        (await ReloadAsync(created.Id)).ShowWeekly.Should().BeFalse();
    }

    [Fact]
    public async Task Update_toggles_ShowWeekly_and_null_leaves_it_unchanged()
    {
        var user = await NewUserAsync("sw-update");
        var svc = new CategoryService(fx);
        var cat = await svc.CreateAsync(user, "Fuel", CategoryKind.Expense);

        await svc.UpdateAsync(user, cat.Id, "Fuel", null, showWeekly: true);
        (await ReloadAsync(cat.Id)).ShowWeekly.Should().BeTrue();

        await svc.UpdateAsync(user, cat.Id, "Petrol", null);
        var renamed = await ReloadAsync(cat.Id);
        renamed.Name.Should().Be("Petrol");
        renamed.ShowWeekly.Should().BeTrue("omitting the flag must not reset it");

        await svc.UpdateAsync(user, cat.Id, "Petrol", null, showWeekly: false);
        (await ReloadAsync(cat.Id)).ShowWeekly.Should().BeFalse();
    }

    [Fact]
    public async Task SetShowWeekly_flips_only_the_flag()
    {
        var user = await NewUserAsync("sw-set");
        var svc = new CategoryService(fx);
        var cat = await svc.CreateAsync(user, "Dining", CategoryKind.Expense, "#1565C0");

        await svc.SetShowWeeklyAsync(user, cat.Id, true);
        var on = await ReloadAsync(cat.Id);
        on.ShowWeekly.Should().BeTrue();
        on.Name.Should().Be("Dining");
        on.ColorHex.Should().Be("#1565C0");

        await svc.SetShowWeeklyAsync(user, cat.Id, false);
        (await ReloadAsync(cat.Id)).ShowWeekly.Should().BeFalse();
    }

    [Fact]
    public async Task SetShowWeekly_never_turns_on_for_income()
    {
        var user = await NewUserAsync("sw-set-income");
        var svc = new CategoryService(fx);
        var cat = await svc.CreateAsync(user, "Salary", CategoryKind.Income);

        await svc.SetShowWeeklyAsync(user, cat.Id, true);
        (await ReloadAsync(cat.Id)).ShowWeekly.Should().BeFalse();
    }

    [Fact]
    public async Task SetShowWeekly_rejects_another_users_category()
    {
        var owner = await NewUserAsync("sw-set-owner");
        var other = await NewUserAsync("sw-set-other");
        var svc = new CategoryService(fx);
        var cat = await svc.CreateAsync(owner, "Snacks", CategoryKind.Expense);

        var act = () => svc.SetShowWeeklyAsync(other, cat.Id, true);
        await act.Should().ThrowAsync<CategoryException>();
        (await ReloadAsync(cat.Id)).ShowWeekly.Should().BeFalse();
    }

    [Fact]
    public async Task Seeded_Groceries_has_weekly_view_on_and_nothing_else_does()
    {
        var user = await NewUserAsync("sw-seed");
        await new CategoryService(fx).EnsureDefaultsAsync(user);

        await using var ctx = fx.NewContext();
        var weekly = await ctx.Categories.Where(c => c.UserId == user && c.ShowWeekly).Select(c => c.Name).ToListAsync();
        weekly.Should().Equal("Groceries");
    }
}
