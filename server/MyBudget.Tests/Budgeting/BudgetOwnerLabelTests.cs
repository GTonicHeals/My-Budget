using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MyBudget.Features.Budgeting.Domain;
using MyBudget.Features.Budgeting.Services;
using MyBudget.Tests.Infrastructure;

namespace MyBudget.Tests.Budgeting;

/// <summary>
/// The Budget owner picker label shows a display name, never a full email address. In this slice the
/// only Budget owner a user can view is themself.
/// </summary>
public class BudgetOwnerLabelTests(SqliteInMemoryFixture fx) : IClassFixture<SqliteInMemoryFixture>
{
    private async Task SeedAsync(string id, string? displayName, string? email)
    {
        await using var ctx = fx.NewContext();
        var u = TestData.User(id);
        u.DisplayName = displayName;
        u.Email = email;
        u.NormalizedEmail = email?.ToUpperInvariant();
        ctx.Users.Add(u);
        await ctx.SaveChangesAsync();
    }

    private BudgetingService Service() => new(fx, TimeProvider.System);

    [Fact]
    public async Task Label_uses_the_display_name_when_set()
    {
        await SeedAsync("ol-me", "  Ash ", "ash@example.test");

        var owners = await Service().GetViewableBudgetOwnersAsync("ol-me");

        owners.Should().ContainSingle().Which.Should().BeEquivalentTo(
            new { OwnerUserId = "ol-me", Label = "Ash", IsSelf = true, CanEdit = true });
    }

    [Fact]
    public async Task Label_without_a_display_name_falls_back_to_the_email_local_part_not_the_address()
    {
        await SeedAsync("ol2-me", "  ", "sam@example.test");

        var owners = await Service().GetViewableBudgetOwnersAsync("ol2-me");

        owners.Single().Label.Should().Be("sam");
    }

    [Fact]
    public async Task Label_without_name_or_email_is_Me()
    {
        await SeedAsync("ol3-me", null, null);

        (await Service().GetViewableBudgetOwnersAsync("ol3-me")).Single().Label.Should().Be("Me");
    }
}
