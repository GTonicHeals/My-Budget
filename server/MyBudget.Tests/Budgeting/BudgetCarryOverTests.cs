using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MyBudget.Tests.Infrastructure;
using MyBudget.Features.Budgeting.Domain;
using MyBudget.Features.Budgeting.Services;

namespace MyBudget.Tests.Budgeting;

/// <summary>
/// Covers the envelope (carry-over) maths in <see cref="BudgetingService"/>.
/// </summary>
public class BudgetCarryOverTests(SqliteInMemoryFixture fx) : IClassFixture<SqliteInMemoryFixture>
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

    [Fact]
    public async Task CarryOver_off_uses_template_as_effective_limit()
    {
        const string user = "co-off";
        var cat = await SeedCategoryAsync(user);
        await AddBudgetAsync(user, cat, 2026, 3, 10_000, carryOver: false);
        await AddSpendAsync(user, cat, new DateOnly(2026, 3, 5), 4_000);

        var report = await new BudgetingService(fx, Clock).GetMonthlyReportAsync(user, 2026, 3);
        var row = report.Single(r => r.CategoryId == cat);

        row.TemplateLimitMinor.Should().Be(10_000);
        row.CarryOverEnabled.Should().BeFalse();
        row.CarryOverMinor.Should().Be(0);
        row.LimitMinor.Should().Be(10_000, "with carry-over off the effective cap is just the template");
        (row.LimitMinor - row.SpentMinor).Should().Be(6_000);
    }

    [Fact]
    public async Task CarryOver_rolls_unspent_surplus_forward()
    {
        const string user = "co-surplus";
        var cat = await SeedCategoryAsync(user);
        // Template $100 each month with carry-over on.
        await AddBudgetAsync(user, cat, 2026, 1, 10_000, carryOver: true);
        await AddBudgetAsync(user, cat, 2026, 2, 10_000, carryOver: true);
        await AddBudgetAsync(user, cat, 2026, 3, 10_000, carryOver: true);
        // Spent $60 in Jan, $90 in Feb → $40 + $10 unspent = $50 surplus rolling into March.
        await AddSpendAsync(user, cat, new DateOnly(2026, 1, 10), 6_000);
        await AddSpendAsync(user, cat, new DateOnly(2026, 2, 10), 9_000);

        var report = await new BudgetingService(fx, Clock).GetMonthlyReportAsync(user, 2026, 3);
        var row = report.Single(r => r.CategoryId == cat);

        row.CarryOverEnabled.Should().BeTrue();
        row.CarryOverMinor.Should().Be(5_000, "(2 prior months × 10000) − 15000 spent = 5000 surplus");
        row.LimitMinor.Should().Be(15_000, "March cap = template 10000 + 5000 rolled over");
    }

    [Fact]
    public async Task CarryOver_drastic_overspend_floors_effective_limit_at_zero()
    {
        const string user = "co-overspend";
        var cat = await SeedCategoryAsync(user);
        await AddBudgetAsync(user, cat, 2026, 1, 10_000, carryOver: true);
        await AddBudgetAsync(user, cat, 2026, 2, 10_000, carryOver: true);
        await AddSpendAsync(user, cat, new DateOnly(2026, 1, 10), 25_000); // blew $250 on a $100 budget

        var report = await new BudgetingService(fx, Clock).GetMonthlyReportAsync(user, 2026, 2);
        var row = report.Single(r => r.CategoryId == cat);

        row.CarryOverMinor.Should().Be(-15_000, "(1 × 10000) − 25000 = −15000 deficit");
        row.LimitMinor.Should().Be(0, "a deficit cannot drive the effective cap below zero");
    }

    [Fact]
    public async Task Spend_before_the_first_budget_month_does_not_draw_down_the_envelope()
    {
        const string user = "co-pre";
        var cat = await SeedCategoryAsync(user);
        // Envelope starts in Feb; a January expense predates it and must be ignored.
        await AddSpendAsync(user, cat, new DateOnly(2026, 1, 15), 99_999);
        await AddBudgetAsync(user, cat, 2026, 2, 10_000, carryOver: true);
        await AddBudgetAsync(user, cat, 2026, 3, 10_000, carryOver: true);

        var report = await new BudgetingService(fx, Clock).GetMonthlyReportAsync(user, 2026, 3);
        var row = report.Single(r => r.CategoryId == cat);

        row.CarryOverMinor.Should().Be(10_000, "only the Feb→Mar window counts: 1×10000 − 0 spent");
        row.LimitMinor.Should().Be(20_000);
    }

    [Fact]
    public async Task CarryOver_uses_each_months_actual_cap_not_the_current_template()
    {
        const string user = "co-varying";
        var cat = await SeedCategoryAsync(user);
        // Last month budgeted $250 and only $170 was spent → a real $80 surplus, even though this
        // month's cap drops to $100. The old formula re-valued history at the current template and
        // wrongly produced a deficit; the surplus must follow each month's own stored cap.
        await AddBudgetAsync(user, cat, 2026, 1, 25_000, carryOver: true);
        await AddSpendAsync(user, cat, new DateOnly(2026, 1, 12), 17_000);
        await AddBudgetAsync(user, cat, 2026, 2, 10_000, carryOver: true);

        var report = await new BudgetingService(fx, Clock).GetMonthlyReportAsync(user, 2026, 2);
        var row = report.Single(r => r.CategoryId == cat);

        row.CarryOverMinor.Should().Be(8_000, "last month's $250 cap − $170 spent rolls in as +$80");
        row.LimitMinor.Should().Be(18_000, "Feb cap = template $100 + $80 rolled over");
    }

    // ----- Standing defaults -----

    [Fact]
    public async Task Default_budget_applies_to_months_without_an_explicit_row()
    {
        const string user = "co-default";
        var cat = await SeedCategoryAsync(user);
        var svc = new BudgetingService(fx, Clock);
        await svc.SetCategoryDefaultAsync(user, cat, 150m); // standing $150, no per-month rows set
        await AddSpendAsync(user, cat, new DateOnly(2026, 7, 9), 4_000);

        var report = await svc.GetMonthlyReportAsync(user, 2026, 7);
        var row = report.Single(r => r.CategoryId == cat);

        row.TemplateLimitMinor.Should().Be(15_000, "the default fills in when no explicit row exists");
        row.IsFromDefault.Should().BeTrue();
        row.LimitMinor.Should().Be(15_000);
        (row.LimitMinor - row.SpentMinor).Should().Be(11_000);
    }

    [Fact]
    public async Task Explicit_budget_row_overrides_the_default()
    {
        const string user = "co-default-override";
        var cat = await SeedCategoryAsync(user);
        var svc = new BudgetingService(fx, Clock);
        await svc.SetCategoryDefaultAsync(user, cat, 150m);
        await AddBudgetAsync(user, cat, 2026, 7, 20_000, carryOver: false); // explicit $200 this month

        var report = await svc.GetMonthlyReportAsync(user, 2026, 7);
        var row = report.Single(r => r.CategoryId == cat);

        row.TemplateLimitMinor.Should().Be(20_000, "an explicit row wins over the default");
        row.IsFromDefault.Should().BeFalse();
        row.DefaultBudgetMinor.Should().Be(15_000, "the default is still surfaced for the UI");
    }

    [Fact]
    public async Task SetCategoryDefault_round_trips_and_a_non_positive_amount_clears_it()
    {
        const string user = "co-default-clear";
        var cat = await SeedCategoryAsync(user);
        var svc = new BudgetingService(fx, Clock);

        await svc.SetCategoryDefaultAsync(user, cat, 80m, enableCarryOver: true);
        await using (var ctx = fx.NewContext())
        {
            var c = await ctx.Categories.SingleAsync(x => x.Id == cat);
            c.DefaultBudgetMinor.Should().Be(8_000);
            c.DefaultBudgetCarryOver.Should().BeTrue();
        }

        await svc.SetCategoryDefaultAsync(user, cat, 0m, enableCarryOver: true);
        await using (var ctx = fx.NewContext())
        {
            var c = await ctx.Categories.SingleAsync(x => x.Id == cat);
            c.DefaultBudgetMinor.Should().Be(0);
            c.DefaultBudgetCarryOver.Should().BeFalse("clearing the amount clears the carry-over flag too");
        }
    }

    [Fact]
    public async Task Default_fills_gap_months_in_the_carry_over_window()
    {
        const string user = "co-default-gap";
        var cat = await SeedCategoryAsync(user);
        var svc = new BudgetingService(fx, Clock);
        await svc.SetCategoryDefaultAsync(user, cat, 100m); // standing $100
        // Explicit Jan + Mar with carry-over on; Feb is left to the default.
        await AddBudgetAsync(user, cat, 2026, 1, 10_000, carryOver: true);
        await AddBudgetAsync(user, cat, 2026, 3, 10_000, carryOver: true);
        await AddSpendAsync(user, cat, new DateOnly(2026, 1, 8), 4_000); // Jan spend $40
        await AddSpendAsync(user, cat, new DateOnly(2026, 2, 8), 3_000); // Feb spend $30 (default month)

        var report = await svc.GetMonthlyReportAsync(user, 2026, 3);
        var row = report.Single(r => r.CategoryId == cat);

        row.CarryOverMinor.Should().Be(13_000, "(Jan 100−40) + (Feb default 100−30) = 60 + 70");
        row.LimitMinor.Should().Be(23_000);
    }
}
