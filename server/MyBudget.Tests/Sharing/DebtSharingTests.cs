using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using MyBudget.Features.Debts.Domain;
using MyBudget.Features.Sharing.Domain;
using MyBudget.Features.Sharing.Dtos;
using MyBudget.Features.Sharing.Services;
using MyBudget.Tests.Infrastructure;

namespace MyBudget.Tests.Sharing;

/// <summary>
/// Debt sharing goes through the same family-hub flow as savings goals: a direct grant to an existing family
/// member (no email), surfaced through the shared read methods, revocable in place.
/// </summary>
public class DebtSharingTests(SqliteInMemoryFixture fx) : IClassFixture<SqliteInMemoryFixture>
{
    private static readonly DateTimeOffset Now = new(2026, 3, 1, 12, 0, 0, TimeSpan.Zero);

    private SharingService NewService(FakeUserLookup lookup)
        => new(fx, lookup, new FakeEmailSender(), NullLogger<SharingService>.Instance, new FixedTimeProvider(Now));

    private async Task<int> SeedDebtAsync(string owner)
    {
        await using var ctx = fx.NewContext();
        if (!await ctx.Users.AnyAsync(u => u.Id == owner))
            ctx.Users.Add(TestData.User(owner));
        var debt = new Debt
        {
            UserId = owner, Name = "Mortgage",
            OriginalPrincipalMinor = 5_000_000, CurrentBalanceMinor = 5_000_000, CreatedAt = Now,
        };
        ctx.Debts.Add(debt);
        await ctx.SaveChangesAsync();
        return debt.Id;
    }

    private async Task SeedBudgetShareAsync(string owner, string member)
    {
        await using var ctx = fx.NewContext();
        if (!await ctx.Users.AnyAsync(u => u.Id == member))
            ctx.Users.Add(TestData.User(member));
        ctx.BudgetShares.Add(new BudgetShare
        {
            OwnerUserId = owner, MemberUserId = member, Role = BudgetRole.Editor, GrantedAt = Now,
        });
        await ctx.SaveChangesAsync();
    }

    [Fact]
    public async Task Grant_requires_an_existing_family_member()
    {
        const string owner = "ds-owner1";
        const string stranger = "ds-stranger";
        var debtId = await SeedDebtAsync(owner);
        await using (var ctx = fx.NewContext())
        {
            ctx.Users.Add(TestData.User(stranger));
            await ctx.SaveChangesAsync();
        }
        var svc = NewService(new FakeUserLookup((owner, "o@x.test"), (stranger, "s@x.test")));

        var status = await svc.GrantDebtToPartnerAsync(owner, debtId, stranger);
        status.Should().Be(GrantAccessStatus.NotAPartner, "strangers must go through the invitation flow first");
    }

    [Fact]
    public async Task Grant_to_family_member_succeeds_surfaces_in_members_and_revokes()
    {
        const string owner = "ds-owner2";
        const string member = "ds-member2";
        var debtId = await SeedDebtAsync(owner);
        await SeedBudgetShareAsync(owner, member); // makes them family members
        var svc = NewService(new FakeUserLookup((owner, "o2@x.test"), (member, "m2@x.test")));

        (await svc.GrantDebtToPartnerAsync(owner, debtId, member)).Should().Be(GrantAccessStatus.Granted);

        // The owned debt is offered as a shareable resource, and the grant shows up under the member.
        (await svc.GetOwnedResourcesAsync(owner)).Should().Contain(r => r.ResourceType == ResourceType.Debt && r.ResourceId == debtId);
        var members = await svc.GetMembersAsync(owner);
        members.Single(m => m.MemberUserId == member).SharedDebts.Should().Contain(d => d.DebtId == debtId);

        // A second grant is an idempotent no-op; revoke removes access.
        (await svc.GrantDebtToPartnerAsync(owner, debtId, member)).Should().Be(GrantAccessStatus.AlreadyHasAccess);
        (await svc.RevokeDebtMemberAsync(owner, debtId, member)).Should().BeTrue();
        (await svc.GetMembersAsync(owner)).Where(m => m.MemberUserId == member)
            .SelectMany(m => m.SharedDebts).Should().BeEmpty();
        await using var ctx = fx.NewContext();
        (await ctx.DebtMembers.AnyAsync(m => m.DebtId == debtId && m.UserId == member)).Should().BeFalse();
    }
}
