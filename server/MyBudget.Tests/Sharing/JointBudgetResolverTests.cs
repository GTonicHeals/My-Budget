using FluentAssertions;
using MyBudget.Features.Sharing.Domain;
using MyBudget.Features.Sharing.Services;
using MyBudget.Tests.Infrastructure;

namespace MyBudget.Tests.Sharing;

public class JointBudgetResolverTests(SqliteInMemoryFixture fx) : IClassFixture<SqliteInMemoryFixture>
{
    private JointBudgetResolver Sut() => new(fx);

    /// <summary>Seeds a joint row; an Active pair gets the ledger->partner Editor share accept creates, unless
    /// <paramref name="shareRole"/> overrides it (null = no share).</summary>
    private async Task<int> Seed(string ledger, string partner, JointBudgetStatus status,
        BudgetRole? shareRole = BudgetRole.Editor)
    {
        await using var ctx = fx.NewContext();
        ctx.Users.Add(TestData.User(ledger));
        ctx.Users.Add(TestData.User(partner));
        var j = new JointBudget
        {
            LedgerUserId = ledger,
            PartnerUserId = partner,
            ProposedByUserId = ledger,
            Status = status,
            CreatedAt = DateTimeOffset.UtcNow,
            AcceptedAt = status == JointBudgetStatus.Active ? DateTimeOffset.UtcNow : null,
        };
        ctx.JointBudgets.Add(j);
        if (status == JointBudgetStatus.Active && shareRole is { } role)
            ctx.BudgetShares.Add(new BudgetShare
            {
                OwnerUserId = ledger, MemberUserId = partner, Role = role, GrantedAt = DateTimeOffset.UtcNow,
            });
        await ctx.SaveChangesAsync();
        return j.Id;
    }

    [Fact]
    public async Task Active_partner_resolves_to_ledger_user()
    {
        await Seed("jhr-L1", "jhr-P1", JointBudgetStatus.Active);
        (await Sut().GetLedgerUserIdAsync("jhr-P1")).Should().Be("jhr-L1");
    }

    [Fact]
    public async Task Active_partner_without_editor_share_resolves_to_self()
    {
        await Seed("jhr-L6", "jhr-P6", JointBudgetStatus.Active, BudgetRole.Viewer);
        await Seed("jhr-L7", "jhr-P7", JointBudgetStatus.Active, shareRole: null);

        (await Sut().GetLedgerUserIdAsync("jhr-P6")).Should().Be("jhr-P6");
        (await Sut().GetLedgerUserIdAsync("jhr-P7")).Should().Be("jhr-P7");
    }

    [Fact]
    public async Task GetEffectiveActive_matches_the_resolver()
    {
        var ok = await Seed("jhr-L8", "jhr-P8", JointBudgetStatus.Active);
        await Seed("jhr-L9", "jhr-P9", JointBudgetStatus.Active, BudgetRole.Viewer);
        await Seed("jhr-L10", "jhr-P10", JointBudgetStatus.Proposed);

        (await Sut().GetEffectiveActiveAsync("jhr-P8"))!.Id.Should().Be(ok);
        (await Sut().GetEffectiveActiveAsync("jhr-L8"))!.Id.Should().Be(ok);
        (await Sut().GetEffectiveActiveAsync("jhr-P9")).Should().BeNull();
        (await Sut().GetEffectiveActiveAsync("jhr-L9")).Should().NotBeNull();   // the ledger side keeps its joint view
        (await Sut().GetEffectiveActiveAsync("jhr-P10")).Should().BeNull();
        (await Sut().GetEffectiveActiveAsync("jhr-nobody")).Should().BeNull();
    }

    [Fact]
    public async Task Ledger_user_resolves_to_self()
    {
        await Seed("jhr-L2", "jhr-P2", JointBudgetStatus.Active);
        (await Sut().GetLedgerUserIdAsync("jhr-L2")).Should().Be("jhr-L2");
    }

    [Fact]
    public async Task Proposed_partner_resolves_to_self()
    {
        await Seed("jhr-L3", "jhr-P3", JointBudgetStatus.Proposed);
        (await Sut().GetLedgerUserIdAsync("jhr-P3")).Should().Be("jhr-P3");
    }

    [Fact]
    public async Task Unlinked_user_resolves_to_self()
    {
        (await Sut().GetLedgerUserIdAsync("jhr-nobody")).Should().Be("jhr-nobody");
    }

    [Fact]
    public async Task GetActive_finds_the_row_from_either_side()
    {
        var id = await Seed("jhr-L4", "jhr-P4", JointBudgetStatus.Active);
        (await Sut().GetActiveAsync("jhr-L4"))!.Id.Should().Be(id);
        (await Sut().GetActiveAsync("jhr-P4"))!.Id.Should().Be(id);

        await Seed("jhr-L5", "jhr-P5", JointBudgetStatus.Proposed);
        (await Sut().GetActiveAsync("jhr-L5")).Should().BeNull();
        (await Sut().GetActiveAsync("jhr-P5")).Should().BeNull();
    }
}
