using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MyBudget.Features.Budgeting.Domain;
using MyBudget.Features.Budgeting.Services;
using MyBudget.Features.Sharing.Domain;
using MyBudget.Tests.Infrastructure;

namespace MyBudget.Tests.Budgeting;

/// <summary>
/// The Budget owner picker label shows a display name, never a full email address, and the labels of
/// everyone shared with the viewer are unique.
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

    private async Task SeedFamilyMemberAsync(string me, string ownerId, string? name, string? email = null, BudgetRole role = BudgetRole.Viewer)
    {
        await using var ctx = fx.NewContext();
        var u = TestData.User(ownerId); u.DisplayName = name;
        if (email is not null) { u.Email = email; u.NormalizedEmail = email.ToUpperInvariant(); }
        ctx.Users.Add(u);
        ctx.BudgetShares.Add(new BudgetShare
        {
            OwnerUserId = ownerId, MemberUserId = me, Role = role, GrantedAt = DateTimeOffset.UnixEpoch,
        });
        await ctx.SaveChangesAsync();
    }

    [Fact]
    public async Task Shared_budgets_follow_the_viewer_with_their_role_deciding_CanEdit()
    {
        await SeedAsync("ol4-me", "Ash", null);
        await SeedFamilyMemberAsync("ol4-me", "ol4-misty", "Misty");
        await SeedFamilyMemberAsync("ol4-me", "ol4-brock", "Brock", role: BudgetRole.Editor);

        var owners = await Service().GetViewableBudgetOwnersAsync("ol4-me");

        owners.Select(o => (o.Label, o.IsSelf, o.CanEdit)).Should().Equal(
            ("Ash", true, true), ("Brock", false, true), ("Misty", false, false));
    }

    [Fact]
    public async Task Shared_budget_without_a_display_name_is_labelled_by_the_email_local_part_not_the_address()
    {
        await SeedAsync("ol5-me", "Ash", null);
        await SeedFamilyMemberAsync("ol5-me", "ol5-other", "  ", "dawn@example.test");

        var owners = await Service().GetViewableBudgetOwnersAsync("ol5-me");

        owners.Select(o => o.Label).Should().Equal("Ash", "dawn");
        owners.Should().NotContain(o => o.Label.Contains('@'));
    }

    [Fact]
    public async Task Colliding_local_parts_are_disambiguated_by_email_domain()
    {
        await SeedAsync("ol6-me", "Me", null);
        await SeedFamilyMemberAsync("ol6-me", "ol6-a", null, "alex@gmail.test");
        await SeedFamilyMemberAsync("ol6-me", "ol6-b", null, "alex@work.test");

        var owners = await Service().GetViewableBudgetOwnersAsync("ol6-me");

        owners.Where(o => !o.IsSelf).Select(o => o.Label)
            .Should().BeEquivalentTo("alex (gmail.test)", "alex (work.test)");
    }

    [Fact]
    public async Task Identical_display_names_get_distinct_labels_and_the_viewer_keeps_their_plain_name()
    {
        await SeedAsync("ol7-me", "Sam", null);
        await SeedFamilyMemberAsync("ol7-me", "ol7-a", "Sam", "sam1@same.test");
        await SeedFamilyMemberAsync("ol7-me", "ol7-b", "Sam", "sam2@same.test");

        var owners = await Service().GetViewableBudgetOwnersAsync("ol7-me");

        owners.Select(o => o.Label).Should().OnlyHaveUniqueItems();
        owners.Single(o => o.IsSelf).Label.Should().Be("Sam");
        owners.Should().NotContain(o => o.Label.Contains('@'));
    }
}
