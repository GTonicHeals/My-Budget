using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MyBudget.Data;
using MyBudget.Features.Budgeting.Domain;
using MyBudget.Features.Budgeting.Services;
using MyBudget.Tests.Infrastructure;

namespace MyBudget.Tests.Budgeting;

/// <summary>
/// User-managed categories: create / rename / recolor / archive / restore. The invariant under
/// test throughout: nothing is ever deleted; archiving only hides a category from pickers while
/// its transactions keep pointing at it.
/// </summary>
public class CategoryManagementTests(SqliteInMemoryFixture fx) : IClassFixture<SqliteInMemoryFixture>
{
    private async Task<string> NewUserAsync(string id)
    {
        await using var ctx = fx.NewContext();
        ctx.Users.Add(new AppUser { Id = id, UserName = id, NormalizedUserName = id.ToUpperInvariant() });
        await ctx.SaveChangesAsync();
        return id;
    }

    [Fact]
    public async Task Create_adds_category_that_appears_in_active_list()
    {
        var user = await NewUserAsync("cat-create");
        var svc = new CategoryService(fx);

        var created = await svc.CreateAsync(user, "  Pets  ", CategoryKind.Expense, "#1565C0");

        created.Name.Should().Be("Pets"); // trimmed
        var active = await svc.GetActiveAsync(user);
        active.Should().ContainSingle(c => c.Name == "Pets" && c.Kind == CategoryKind.Expense && c.ColorHex == "#1565C0");
    }

    [Fact]
    public async Task Create_rejects_duplicate_names_case_insensitively()
    {
        var user = await NewUserAsync("cat-dup");
        var svc = new CategoryService(fx);
        await svc.CreateAsync(user, "Pets", CategoryKind.Expense);

        var act = () => svc.CreateAsync(user, "pets", CategoryKind.Income);

        await act.Should().ThrowAsync<CategoryException>().WithMessage("*already have a category named*");
    }

    [Fact]
    public async Task Create_rejects_blank_names()
    {
        var user = await NewUserAsync("cat-blank");
        var act = () => new CategoryService(fx).CreateAsync(user, "   ", CategoryKind.Expense);
        await act.Should().ThrowAsync<CategoryException>();
    }

    [Fact]
    public async Task Update_renames_and_recolors_without_touching_history()
    {
        var user = await NewUserAsync("cat-rename");
        var svc = new CategoryService(fx);
        var cat = await svc.CreateAsync(user, "Diningg", CategoryKind.Expense, "#C62828");

        await using (var ctx = fx.NewContext())
        {
            ctx.Transactions.Add(new Transaction
            {
                UserId = user, CategoryId = cat.Id, AmountMinor = 12_50,
                Date = new DateOnly(2026, 6, 1), Description = "Lunch", CreatedByUserId = user,
            });
            await ctx.SaveChangesAsync();
        }

        await svc.UpdateAsync(user, cat.Id, "Dining", "#AD1457");

        await using (var ctx = fx.NewContext())
        {
            var updated = await ctx.Categories.SingleAsync(c => c.Id == cat.Id);
            updated.Name.Should().Be("Dining");
            updated.ColorHex.Should().Be("#AD1457");
            // The transaction still points at the same category id: renames never orphan history.
            (await ctx.Transactions.CountAsync(t => t.CategoryId == cat.Id)).Should().Be(1);
        }
    }

    [Fact]
    public async Task Update_rejects_taking_another_categorys_name()
    {
        var user = await NewUserAsync("cat-rename-clash");
        var svc = new CategoryService(fx);
        await svc.CreateAsync(user, "Pets", CategoryKind.Expense);
        var other = await svc.CreateAsync(user, "Hobbies", CategoryKind.Expense);

        var act = () => svc.UpdateAsync(user, other.Id, "PETS", null);

        await act.Should().ThrowAsync<CategoryException>();
    }

    [Fact]
    public async Task Update_is_owner_scoped()
    {
        var owner = await NewUserAsync("cat-owner");
        var intruder = await NewUserAsync("cat-intruder");
        var svc = new CategoryService(fx);
        var cat = await svc.CreateAsync(owner, "Private", CategoryKind.Expense);

        var act = () => svc.UpdateAsync(intruder, cat.Id, "Hijacked", null);

        await act.Should().ThrowAsync<CategoryException>().WithMessage("*doesn't exist*");
    }

    [Fact]
    public async Task Archive_hides_from_active_and_restore_brings_back()
    {
        var user = await NewUserAsync("cat-archive");
        var svc = new CategoryService(fx);
        var cat = await svc.CreateAsync(user, "Old Hobby", CategoryKind.Expense);

        await svc.ArchiveAsync(user, cat.Id);
        (await svc.GetActiveAsync(user)).Should().NotContain(c => c.Id == cat.Id);
        (await svc.GetAllAsync(user)).Should().Contain(c => c.Id == cat.Id && c.IsArchived);

        await svc.RestoreAsync(user, cat.Id);
        (await svc.GetActiveAsync(user)).Should().Contain(c => c.Id == cat.Id);
    }

    [Fact]
    public async Task Create_with_name_of_archived_category_suggests_restoring()
    {
        var user = await NewUserAsync("cat-archived-clash");
        var svc = new CategoryService(fx);
        var cat = await svc.CreateAsync(user, "Gym", CategoryKind.Expense);
        await svc.ArchiveAsync(user, cat.Id);

        var act = () => svc.CreateAsync(user, "gym", CategoryKind.Expense);

        await act.Should().ThrowAsync<CategoryException>().WithMessage("*restore it instead*");
    }

    [Fact]
    public async Task Archived_category_with_spend_still_reports_that_month()
    {
        var user = await NewUserAsync("cat-report-kept");
        var catSvc = new CategoryService(fx);
        var cat = await catSvc.CreateAsync(user, "Old Vice", CategoryKind.Expense);

        await using (var ctx = fx.NewContext())
        {
            ctx.Transactions.Add(new Transaction
            {
                UserId = user, CategoryId = cat.Id, AmountMinor = 40_00,
                Date = new DateOnly(2026, 6, 5), Description = "One last time",
            });
            await ctx.SaveChangesAsync();
        }

        await catSvc.ArchiveAsync(user, cat.Id);

        var budgeting = new BudgetingService(fx, TimeProvider.System);
        var report = await budgeting.GetMonthlyReportAsync(user, 2026, 6);
        report.Should().ContainSingle(r => r.CategoryId == cat.Id)
            .Which.SpentMinor.Should().Be(40_00);

        // A month where it was dormant must NOT list it.
        var dormantMonth = await budgeting.GetMonthlyReportAsync(user, 2026, 7);
        dormantMonth.Should().NotContain(r => r.CategoryId == cat.Id);
    }

    [Theory]
    [InlineData("\"><img src=x onerror=alert(1)>")]
    [InlineData("red;background:url(x)")]
    [InlineData("#12345G")]
    public async Task Create_and_update_drop_a_colour_that_is_not_a_hex_code(string bad)
    {
        // Colours are rendered into style attributes, so only a plain #rgb / #rrggbb value may be stored.
        var user = await NewUserAsync("cat-color-" + Math.Abs(bad.GetHashCode()));
        var svc = new CategoryService(fx);

        var created = await svc.CreateAsync(user, "Pets", CategoryKind.Expense, bad);
        created.ColorHex.Should().BeNull();

        await svc.UpdateAsync(user, created.Id, "Pets", "#1565c0");
        (await svc.GetActiveAsync(user)).Single().ColorHex.Should().Be("#1565c0");

        await svc.UpdateAsync(user, created.Id, "Pets", bad);
        (await svc.GetActiveAsync(user)).Single().ColorHex.Should().BeNull();
    }
}
