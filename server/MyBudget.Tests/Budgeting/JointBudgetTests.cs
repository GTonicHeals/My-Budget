using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MyBudget.Tests.Infrastructure;
using MyBudget.Features.Budgeting.Domain;
using MyBudget.Features.Budgeting.Dtos;
using MyBudget.Features.Budgeting.Services;
using MyBudget.Features.Sharing.Domain;

namespace MyBudget.Tests.Budgeting;

/// <summary>
/// Joint budget routing and reading: a family member with an Editor <see cref="BudgetShare"/> logs transactions
/// into the owner's ledger (stored under the owner, CreatedBy = the member) so the owner's monthly Spent picks
/// them up; a Viewer reads but never writes. The joint budget lifecycle (propose, accept, leave) is tested with
/// the joint budget service.
/// </summary>
public class JointBudgetTests(SqliteInMemoryFixture fx) : IClassFixture<SqliteInMemoryFixture>
{
    private static readonly TimeProvider Clock =
        new FixedTimeProvider(new DateTimeOffset(2026, 5, 20, 12, 0, 0, TimeSpan.Zero));
    private static readonly DateOnly May10 = new(2026, 5, 10);

    private TransactionService Svc() => new(fx, Clock, new BudgetingService(fx, Clock));

    /// <summary>Seeds owner + member (+ optional share) and one active expense category for the owner.</summary>
    private async Task<int> SeedAsync(string owner, string member, BudgetRole? role, string? memberName = "Sam")
    {
        await using var ctx = fx.NewContext();
        var o = TestData.User(owner); o.DisplayName = "Alex";
        var m = TestData.User(member); m.DisplayName = memberName;
        ctx.Users.AddRange(o, m);
        if (role is { } r)
            ctx.BudgetShares.Add(new BudgetShare
            {
                OwnerUserId = owner, MemberUserId = member, Role = r, GrantedAt = DateTimeOffset.UnixEpoch,
            });
        var cat = new Category { UserId = owner, Name = "Groceries", Kind = CategoryKind.Expense };
        ctx.Categories.Add(cat);
        await ctx.SaveChangesAsync();
        return cat.Id;
    }

    private static TransactionInput Input(int categoryId, decimal amount = 25m) =>
        new(categoryId, amount, May10, Description: "Milk");

    [Fact]
    public async Task Editor_logs_into_owners_ledger_and_it_counts_in_owners_spent()
    {
        var cat = await SeedAsync("jb-own1", "jb-mem1", BudgetRole.Editor);

        var tx = await Svc().AddToLedgerAsync("jb-mem1", "jb-own1", Input(cat, 25m));

        tx.Should().NotBeNull();
        tx!.UserId.Should().Be("jb-own1");
        tx.CreatedByUserId.Should().Be("jb-mem1");
        var report = await new BudgetingService(fx, Clock).GetMonthlyReportAsync("jb-own1", 2026, 5);
        report.Single(r => r.CategoryId == cat).SpentMinor.Should().Be(2500);
    }

    [Fact]
    public async Task Owner_logging_into_own_ledger_leaves_CreatedBy_null()
    {
        var cat = await SeedAsync("jb-own2", "jb-mem2", null);

        var tx = await Svc().AddToLedgerAsync("jb-own2", "jb-own2", Input(cat));

        tx!.CreatedByUserId.Should().BeNull();
    }

    [Theory]
    [InlineData(BudgetRole.Viewer)]
    [InlineData(null)]
    public async Task Viewer_or_stranger_cannot_log_into_owners_ledger(BudgetRole? role)
    {
        var suffix = role?.ToString() ?? "none";
        var cat = await SeedAsync($"jb-own3-{suffix}", $"jb-mem3-{suffix}", role);

        var tx = await Svc().AddToLedgerAsync($"jb-mem3-{suffix}", $"jb-own3-{suffix}", Input(cat));

        tx.Should().BeNull();
        await using var ctx = fx.NewContext();
        (await ctx.Transactions.AnyAsync(t => t.UserId == $"jb-own3-{suffix}")).Should().BeFalse();
    }

    [Fact]
    public async Task Category_not_owned_by_target_owner_is_rejected()
    {
        await SeedAsync("jb-own4", "jb-mem4", BudgetRole.Editor);
        int memberCat;
        await using (var ctx = fx.NewContext())
        {
            var c = new Category { UserId = "jb-mem4", Name = "Mine", Kind = CategoryKind.Expense };
            ctx.Categories.Add(c);
            await ctx.SaveChangesAsync();
            memberCat = c.Id;
        }

        var act = () => Svc().AddToLedgerAsync("jb-mem4", "jb-own4", Input(memberCat));

        await act.Should().ThrowAsync<TransactionException>();
    }

    [Fact]
    public async Task Archived_owner_category_is_rejected()
    {
        var cat = await SeedAsync("jb-own5", "jb-mem5", BudgetRole.Editor);
        await using (var ctx = fx.NewContext())
        {
            (await ctx.Categories.SingleAsync(c => c.Id == cat)).IsArchived = true;
            await ctx.SaveChangesAsync();
        }

        var act = () => Svc().AddToLedgerAsync("jb-mem5", "jb-own5", Input(cat));

        await act.Should().ThrowAsync<TransactionException>();
    }

    [Fact]
    public async Task Member_reads_joint_ledger_with_logged_by_names_never_email()
    {
        var cat = await SeedAsync("jb-own6", "jb-mem6", BudgetRole.Viewer);
        await using (var ctx = fx.NewContext())
        {
            ctx.Transactions.Add(new Transaction
            {
                UserId = "jb-own6", CategoryId = cat, AmountMinor = 100, Date = May10,
            });
            ctx.Transactions.Add(new Transaction
            {
                UserId = "jb-own6", CategoryId = cat, AmountMinor = 200, Date = May10,
                CreatedByUserId = "jb-mem6",
            });
            await ctx.SaveChangesAsync();
        }

        var asMember = await Svc().GetLedgerPageAsync("jb-mem6", "jb-own6", new TransactionQuery(0, 25));
        var asOwner = await Svc().GetLedgerPageAsync("jb-own6", "jb-own6", new TransactionQuery(0, 25));

        asMember.Should().NotBeNull();
        asMember!.Items.Should().HaveCount(2);
        asMember.Items.Single(r => r.Transaction.AmountMinor == 100).LoggedBy.Should().BeNull();
        asMember.Items.Single(r => r.Transaction.AmountMinor == 200).LoggedBy.Should().Be("You");
        asOwner!.Items.Single(r => r.Transaction.AmountMinor == 200).LoggedBy.Should().Be("Sam");
    }

    [Fact]
    public async Task Logged_by_falls_back_to_Partner_without_a_display_name()
    {
        var cat = await SeedAsync("jb-own7", "jb-mem7", BudgetRole.Editor, memberName: null);
        await Svc().AddToLedgerAsync("jb-mem7", "jb-own7", Input(cat));

        var page = await Svc().GetLedgerPageAsync("jb-own7", "jb-own7", new TransactionQuery(0, 25));

        page!.Items.Single().LoggedBy.Should().Be("Partner");
    }

    [Fact]
    public async Task Stranger_cannot_read_ledger()
    {
        await SeedAsync("jb-own8", "jb-mem8", null);

        var page = await Svc().GetLedgerPageAsync("jb-mem8", "jb-own8", new TransactionQuery(0, 25));

        page.Should().BeNull();
    }

    [Fact]
    public async Task Editor_can_edit_and_delete_in_joint_ledger()
    {
        var cat = await SeedAsync("jb-own9", "jb-mem9", BudgetRole.Editor);
        int ownerTxId;
        await using (var ctx = fx.NewContext())
        {
            var t = new Transaction { UserId = "jb-own9", CategoryId = cat, AmountMinor = 100, Date = May10 };
            ctx.Transactions.Add(t);
            await ctx.SaveChangesAsync();
            ownerTxId = t.Id;
        }

        (await Svc().UpdateInLedgerAsync("jb-mem9", "jb-own9", ownerTxId, Input(cat, 7m))).Should().BeTrue();
        await using (var ctx = fx.NewContext())
            (await ctx.Transactions.SingleAsync(t => t.Id == ownerTxId)).AmountMinor.Should().Be(700);

        (await Svc().DeleteInLedgerAsync("jb-mem9", "jb-own9", ownerTxId)).Should().BeTrue();
        await using (var ctx = fx.NewContext())
            (await ctx.Transactions.AnyAsync(t => t.Id == ownerTxId)).Should().BeFalse();
    }

    [Fact]
    public async Task Viewer_cannot_edit_or_delete_in_joint_ledger()
    {
        var cat = await SeedAsync("jb-own10", "jb-mem10", BudgetRole.Viewer);
        int ownerTxId;
        await using (var ctx = fx.NewContext())
        {
            var t = new Transaction { UserId = "jb-own10", CategoryId = cat, AmountMinor = 100, Date = May10 };
            ctx.Transactions.Add(t);
            await ctx.SaveChangesAsync();
            ownerTxId = t.Id;
        }

        (await Svc().UpdateInLedgerAsync("jb-mem10", "jb-own10", ownerTxId, Input(cat, 7m))).Should().BeFalse();
        (await Svc().DeleteInLedgerAsync("jb-mem10", "jb-own10", ownerTxId)).Should().BeFalse();

        await using var check = fx.NewContext();
        (await check.Transactions.SingleAsync(t => t.Id == ownerTxId)).AmountMinor.Should().Be(100);
    }

    [Fact]
    public async Task Editor_cannot_move_a_joint_row_to_a_category_the_owner_does_not_own()
    {
        var cat = await SeedAsync("jb-own11", "jb-mem11", BudgetRole.Editor);
        var tx = await Svc().AddToLedgerAsync("jb-mem11", "jb-own11", Input(cat));
        int memberCat;
        await using (var ctx = fx.NewContext())
        {
            var c = new Category { UserId = "jb-mem11", Name = "Mine", Kind = CategoryKind.Expense };
            ctx.Categories.Add(c);
            await ctx.SaveChangesAsync();
            memberCat = c.Id;
        }

        var act = () => Svc().UpdateInLedgerAsync("jb-mem11", "jb-own11", tx!.Id, Input(memberCat));

        await act.Should().ThrowAsync<TransactionException>();
    }

    [Fact]
    public async Task Default_budget_preference_round_trips_and_falls_back_when_share_revoked()
    {
        await SeedAsync("jb-own12", "jb-mem12", BudgetRole.Editor);
        var svc = Svc();

        (await svc.SetDefaultTransactionBudgetOwnerIdAsync("jb-mem12", "jb-own12")).Should().BeTrue();
        (await svc.GetDefaultTransactionBudgetOwnerIdAsync("jb-mem12")).Should().Be("jb-own12");

        await using (var ctx = fx.NewContext())
        {
            ctx.BudgetShares.Remove(await ctx.BudgetShares.SingleAsync(s => s.MemberUserId == "jb-mem12"));
            await ctx.SaveChangesAsync();
        }

        (await svc.GetDefaultTransactionBudgetOwnerIdAsync("jb-mem12")).Should().BeNull();
    }

    [Fact]
    public async Task Default_budget_preference_rejects_viewer_share_and_falls_back_on_downgrade()
    {
        await SeedAsync("jb-own13", "jb-mem13", BudgetRole.Editor);
        var svc = Svc();
        await svc.SetDefaultTransactionBudgetOwnerIdAsync("jb-mem13", "jb-own13");

        await using (var ctx = fx.NewContext())
        {
            (await ctx.BudgetShares.SingleAsync(s => s.MemberUserId == "jb-mem13")).Role = BudgetRole.Viewer;
            await ctx.SaveChangesAsync();
        }

        (await svc.GetDefaultTransactionBudgetOwnerIdAsync("jb-mem13")).Should().BeNull();
        (await svc.SetDefaultTransactionBudgetOwnerIdAsync("jb-mem13", "jb-own13")).Should().BeFalse();
        (await svc.SetDefaultTransactionBudgetOwnerIdAsync("jb-mem13", null)).Should().BeTrue();
    }

    [Theory]
    [InlineData(BudgetRole.Editor, LedgerAccess.Edit)]
    [InlineData(BudgetRole.Viewer, LedgerAccess.Read)]
    [InlineData(null, LedgerAccess.None)]
    public async Task Ledger_access_follows_share_role(BudgetRole? role, LedgerAccess expected)
    {
        var suffix = role?.ToString() ?? "none";
        await SeedAsync($"jb-own14-{suffix}", $"jb-mem14-{suffix}", role);

        (await Svc().GetLedgerAccessAsync($"jb-mem14-{suffix}", $"jb-own14-{suffix}")).Should().Be(expected);
        (await Svc().GetLedgerAccessAsync($"jb-own14-{suffix}", $"jb-own14-{suffix}")).Should().Be(LedgerAccess.Edit);
    }
    // ── Joint household (Active JointBudget) ──────────────────────────────────

    private async Task<int> SeedJointAsync(string ledger, string partner)
    {
        var cat = await SeedAsync(ledger, partner, BudgetRole.Editor);
        await using var ctx = fx.NewContext();
        ctx.JointBudgets.Add(new JointBudget
        {
            LedgerUserId = ledger, PartnerUserId = partner, ProposedByUserId = ledger,
            Status = JointBudgetStatus.Active, CreatedAt = DateTimeOffset.UnixEpoch, AcceptedAt = DateTimeOffset.UnixEpoch,
        });
        await ctx.SaveChangesAsync();
        return cat;
    }

    [Fact]
    public async Task Owners_list_hides_the_joint_pair_but_keeps_third_party_shares()
    {
        await SeedJointAsync("jb-own15", "jb-mem15");
        await using (var ctx = fx.NewContext())
        {
            var t = TestData.User("jb-third15"); t.DisplayName = "Tess";
            ctx.Users.Add(t);
            ctx.BudgetShares.AddRange(
                new BudgetShare { OwnerUserId = "jb-third15", MemberUserId = "jb-mem15", Role = BudgetRole.Viewer, GrantedAt = DateTimeOffset.UnixEpoch },
                // Partner -> ledger share: points at the partner's dormant budget; hidden from the ledger user too.
                new BudgetShare { OwnerUserId = "jb-mem15", MemberUserId = "jb-own15", Role = BudgetRole.Editor, GrantedAt = DateTimeOffset.UnixEpoch });
            await ctx.SaveChangesAsync();
        }
        var svc = new BudgetingService(fx, Clock);

        var asPartner = await svc.GetViewableBudgetOwnersAsync("jb-mem15");
        var asLedger = await svc.GetViewableBudgetOwnersAsync("jb-own15");

        asPartner.Select(o => o.OwnerUserId).Should().Equal("jb-mem15", "jb-third15");
        asLedger.Select(o => o.OwnerUserId).Should().Equal("jb-own15");
    }

    [Fact]
    public async Task Joint_ledger_rows_without_creator_show_ledger_owner_name_to_partner()
    {
        var cat = await SeedJointAsync("jb-own16", "jb-mem16");
        await Svc().AddAsync("jb-own16", Input(cat));

        var asPartner = await Svc().GetLedgerPageAsync("jb-mem16", "jb-own16", new TransactionQuery(0, 25));
        var asLedger = await Svc().GetLedgerPageAsync("jb-own16", "jb-own16", new TransactionQuery(0, 25));

        asPartner!.Items.Single().LoggedBy.Should().Be("Alex");
        asLedger!.Items.Single().LoggedBy.Should().Be("You");
    }

    [Fact]
    public async Task Non_joint_ledger_rows_without_creator_keep_null_logged_by()
    {
        var cat = await SeedAsync("jb-own17", "jb-mem17", BudgetRole.Editor);
        await Svc().AddAsync("jb-own17", Input(cat));

        var asMember = await Svc().GetLedgerPageAsync("jb-mem17", "jb-own17", new TransactionQuery(0, 25));
        var asOwner = await Svc().GetLedgerPageAsync("jb-own17", "jb-own17", new TransactionQuery(0, 25));

        asMember!.Items.Single().LoggedBy.Should().BeNull();
        asOwner!.Items.Single().LoggedBy.Should().BeNull();
    }
}
