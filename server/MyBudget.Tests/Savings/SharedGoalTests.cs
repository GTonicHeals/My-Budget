using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MyBudget.Features.Budgeting.Domain;
using MyBudget.Features.Budgeting.Services;
using MyBudget.Features.Savings.Domain;
using MyBudget.Features.Savings.Dtos;
using MyBudget.Features.Savings.Services;
using MyBudget.Features.Sharing.Domain;
using MyBudget.Tests.Infrastructure;

namespace MyBudget.Tests.Savings;

/// <summary>Member access to a savings goal: a Viewer reads, an Editor adjusts, a stranger gets nothing.</summary>
public class SharedGoalTests(SqliteInMemoryFixture fx) : IClassFixture<SqliteInMemoryFixture>
{
    private static readonly DateTimeOffset Now = new(2026, 2, 10, 12, 0, 0, TimeSpan.Zero);
    private static DateOnly Today => DateOnly.FromDateTime(Now.UtcDateTime);
    private SavingsService NewService() => new(fx, new FixedTimeProvider(Now));

    private sealed record Trio(string Owner, string Member, string Stranger, int GoalId);

    private async Task<Trio> SeedAsync(SavingsAccountRole? role, string name = "Shared goal", bool archived = false)
    {
        var id = Guid.NewGuid().ToString("N")[..8];
        var (owner, member, stranger) = ($"sg-o-{id}", $"sg-m-{id}", $"sg-s-{id}");
        await using var ctx = fx.NewContext();
        ctx.Users.AddRange(TestData.User(owner), TestData.User(member), TestData.User(stranger));
        await ctx.SaveChangesAsync();
        var goal = new SavingsAccount { UserId = owner, Name = name, CurrentBalanceMinor = 10_000, IsArchived = archived, CreatedAt = Now };
        ctx.SavingsAccounts.Add(goal);
        await ctx.SaveChangesAsync();
        ctx.SavingsContributions.Add(new SavingsContribution
        {
            UserId = owner, SavingsAccountId = goal.Id, AmountMinor = 10_000, Date = Today, Source = SavingsContributionSource.Manual,
        });
        if (role is { } r)
            ctx.SavingsAccountMembers.Add(new SavingsAccountMember { SavingsAccountId = goal.Id, UserId = member, Role = r, GrantedAt = Now });
        await ctx.SaveChangesAsync();
        return new Trio(owner, member, stranger, goal.Id);
    }

    private async Task<long> BalanceAsync(int goalId)
    {
        await using var ctx = fx.NewContext();
        return (await ctx.SavingsAccounts.SingleAsync(a => a.Id == goalId)).CurrentBalanceMinor;
    }

    private async Task<int> ContributionCountAsync(int goalId)
    {
        await using var ctx = fx.NewContext();
        return await ctx.SavingsContributions.CountAsync(c => c.SavingsAccountId == goalId);
    }

    [Theory]
    [InlineData(SavingsAccountRole.Viewer)]
    [InlineData(SavingsAccountRole.Editor)]
    public async Task A_member_sees_the_goal_and_its_whole_history(SavingsAccountRole role)
    {
        var t = await SeedAsync(role);
        var svc = NewService();

        (await svc.GetAccountsAsync(t.Member)).Should().ContainSingle(s => s.Account.Id == t.GoalId && !s.IsOwned);
        (await svc.HasAccessAsync(t.Member, t.GoalId)).Should().BeTrue();
        (await svc.GetContributionsAsync(t.Member, t.GoalId)).Should().ContainSingle();
    }

    [Fact]
    public async Task A_stranger_sees_nothing_and_cannot_write()
    {
        var t = await SeedAsync(role: null);
        var svc = NewService();

        (await svc.GetAccountsAsync(t.Stranger)).Should().BeEmpty();
        (await svc.HasAccessAsync(t.Stranger, t.GoalId)).Should().BeFalse();
        (await svc.GetContributionsAsync(t.Stranger, t.GoalId)).Should().BeEmpty();
        (await svc.AdjustAsync(t.Stranger, t.GoalId, 5m, Today, isWithdrawal: false)).Should().BeFalse();
        (await svc.ReconcileAsync(t.Stranger, t.GoalId, 1m, Today)).Should().BeFalse();
        (await svc.UpdateContributionAsync(t.Stranger, 1, 5m, Today, false)).Should().BeFalse();
        (await BalanceAsync(t.GoalId)).Should().Be(10_000);
        (await ContributionCountAsync(t.GoalId)).Should().Be(1);
    }

    [Fact]
    public async Task A_viewer_cannot_adjust_reconcile_or_edit_and_nothing_changes()
    {
        var t = await SeedAsync(SavingsAccountRole.Viewer);
        var svc = NewService();
        int contributionId;
        await using (var ctx = fx.NewContext())
            contributionId = (await ctx.SavingsContributions.SingleAsync(c => c.SavingsAccountId == t.GoalId)).Id;

        (await svc.AdjustAsync(t.Member, t.GoalId, 5m, Today, isWithdrawal: false)).Should().BeFalse();
        (await svc.AdjustAsync(t.Member, t.GoalId, 5m, Today, isWithdrawal: true)).Should().BeFalse();
        (await svc.ReconcileAsync(t.Member, t.GoalId, 1m, Today)).Should().BeFalse();
        (await svc.UpdateContributionAsync(t.Member, contributionId, 5m, Today, false)).Should().BeFalse();

        (await BalanceAsync(t.GoalId)).Should().Be(10_000);
        (await ContributionCountAsync(t.GoalId)).Should().Be(1);
        await using var ctx2 = fx.NewContext();
        (await ctx2.Transactions.AnyAsync(x => x.UserId == t.Member)).Should().BeFalse("a refused write leaves no mirror row");
    }

    [Fact]
    public async Task An_editor_adjusts_reconciles_and_edits_but_cannot_rename_archive_or_delete()
    {
        var t = await SeedAsync(SavingsAccountRole.Editor);
        var svc = NewService();

        (await svc.AdjustAsync(t.Member, t.GoalId, 20m, Today, isWithdrawal: false, note: "mine")).Should().BeTrue();
        (await BalanceAsync(t.GoalId)).Should().Be(12_000);
        int mine, owners;
        await using (var ctx = fx.NewContext())
        {
            mine = (await ctx.SavingsContributions.SingleAsync(c => c.SavingsAccountId == t.GoalId && c.UserId == t.Member)).Id;
            owners = (await ctx.SavingsContributions.SingleAsync(c => c.SavingsAccountId == t.GoalId && c.UserId == t.Owner)).Id;
        }
        // An Editor may correct any manual entry on the goal, including the owner's.
        (await svc.UpdateContributionAsync(t.Member, mine, 30m, Today, false)).Should().BeTrue();
        (await svc.UpdateContributionAsync(t.Member, owners, 50m, Today, false)).Should().BeTrue();
        (await BalanceAsync(t.GoalId)).Should().Be(8_000);
        (await svc.ReconcileAsync(t.Member, t.GoalId, 100m, Today)).Should().BeTrue();
        (await BalanceAsync(t.GoalId)).Should().Be(10_000);

        (await svc.UpdateAccountAsync(t.Member, t.GoalId, new SavingsAccountInput("Renamed", 1m))).Should().BeFalse();
        (await svc.ArchiveAccountAsync(t.Member, t.GoalId)).Should().BeFalse();
        (await svc.RestoreAccountAsync(t.Member, t.GoalId)).Should().BeFalse();
        (await svc.DeleteAccountAsync(t.Member, t.GoalId)).Should().BeFalse();
        await using var ctx2 = fx.NewContext();
        var goal = await ctx2.SavingsAccounts.SingleAsync(a => a.Id == t.GoalId);
        (goal.Name, goal.IsArchived).Should().Be(("Shared goal", false));
        // The mirror row lands in the Editor's own ledger, not the owner's.
        (await ctx2.Transactions.CountAsync(x => x.UserId == t.Member)).Should().Be(1);
        (await ctx2.Transactions.AnyAsync(x => x.UserId == t.Owner)).Should().BeFalse();
    }

    [Fact]
    public async Task Shared_goal_balance_invariant_holds_across_members()
    {
        var t = await SeedAsync(SavingsAccountRole.Editor);
        var svc = NewService();

        await svc.AdjustAsync(t.Owner, t.GoalId, 15m, Today, isWithdrawal: false);
        await svc.AdjustAsync(t.Member, t.GoalId, 40m, Today, isWithdrawal: false);
        await svc.AdjustAsync(t.Member, t.GoalId, 5m, Today, isWithdrawal: true);
        await svc.AdjustAsync(t.Owner, t.GoalId, 2.50m, Today, isWithdrawal: true);

        await using var ctx = fx.NewContext();
        var goal = await ctx.SavingsAccounts.SingleAsync(a => a.Id == t.GoalId);
        var rows = await ctx.SavingsContributions.Where(c => c.SavingsAccountId == t.GoalId).ToListAsync();
        rows.Select(r => r.UserId).Distinct().Should().BeEquivalentTo([t.Owner, t.Member]);
        goal.CurrentBalanceMinor.Should().Be(rows.Sum(r => r.AmountMinor)).And.Be(10_000 + 1_500 + 4_000 - 500 - 250);
    }

    [Fact]
    public async Task Revoking_a_member_takes_effect_on_the_next_call()
    {
        var t = await SeedAsync(SavingsAccountRole.Editor);
        var svc = NewService();
        (await svc.AdjustAsync(t.Member, t.GoalId, 1m, Today, false)).Should().BeTrue();

        await using (var ctx = fx.NewContext())
        {
            ctx.SavingsAccountMembers.RemoveRange(ctx.SavingsAccountMembers.Where(m => m.SavingsAccountId == t.GoalId));
            await ctx.SaveChangesAsync();
        }

        (await svc.HasAccessAsync(t.Member, t.GoalId)).Should().BeFalse();
        (await svc.GetAccountsAsync(t.Member)).Should().BeEmpty();
        (await svc.GetContributionsAsync(t.Member, t.GoalId)).Should().BeEmpty();
        (await svc.AdjustAsync(t.Member, t.GoalId, 1m, Today, false)).Should().BeFalse();
        (await BalanceAsync(t.GoalId)).Should().Be(10_100);
    }

    [Fact]
    public async Task Demoting_an_editor_to_viewer_takes_effect_on_the_next_call()
    {
        var t = await SeedAsync(SavingsAccountRole.Editor);
        var svc = NewService();
        await using (var ctx = fx.NewContext())
        {
            (await ctx.SavingsAccountMembers.SingleAsync(m => m.SavingsAccountId == t.GoalId)).Role = SavingsAccountRole.Viewer;
            await ctx.SaveChangesAsync();
        }

        (await svc.AdjustAsync(t.Member, t.GoalId, 1m, Today, false)).Should().BeFalse();
        (await svc.HasAccessAsync(t.Member, t.GoalId)).Should().BeTrue();
    }

    [Fact]
    public async Task Archived_shared_goals_are_listed_as_archived_for_members_and_report_archived()
    {
        var t = await SeedAsync(SavingsAccountRole.Viewer, archived: true);
        var svc = NewService();

        (await svc.GetAccountsAsync(t.Member)).Should().BeEmpty();
        (await svc.GetArchivedAccountsAsync(t.Member)).Should().ContainSingle(s => s.Account.Id == t.GoalId && !s.IsOwned);
        (await svc.IsArchivedAsync(t.Member, t.GoalId)).Should().BeTrue();
        (await svc.IsArchivedAsync(t.Stranger, t.GoalId)).Should().BeFalse();
    }

    [Fact]
    public async Task Deleting_a_goal_a_member_funded_from_their_Checking_posts_an_offset_on_the_members_own_ledger()
    {
        // Neither user is in a joint budget. The member drew 300 from their own Checking into the owner's goal.
        var t = await SeedAsync(SavingsAccountRole.Editor, archived: true);
        await using (var ctx = fx.NewContext())
        {
            var salary = new Category { UserId = t.Member, Name = "Salary", Kind = CategoryKind.Income };
            ctx.Categories.Add(salary);
            ctx.Transactions.Add(new Transaction { UserId = t.Member, Category = salary, AmountMinor = 100_000, Date = Today });
            ctx.SavingsContributions.Add(new SavingsContribution
            {
                UserId = t.Member, SavingsAccountId = t.GoalId, AmountMinor = 30_000, Date = Today,
                Source = SavingsContributionSource.IncomeAllocation,
            });
            (await ctx.SavingsAccounts.SingleAsync(a => a.Id == t.GoalId)).CurrentBalanceMinor = 40_000;
            await ctx.SaveChangesAsync();
        }
        var budgeting = new BudgetingService(fx, new FixedTimeProvider(Now));
        (await budgeting.GetCheckingBalanceMinorAsync(t.Member)).Should().Be(70_000);

        (await NewService().DeleteAccountAsync(t.Owner, t.GoalId)).Should().BeTrue();

        (await budgeting.GetCheckingBalanceMinorAsync(t.Member)).Should().Be(70_000, "the member's Checking keeps the 300 it spent");
        (await budgeting.GetCheckingBalanceMinorAsync(t.Owner)).Should().Be(40_000, "the goal's balance returns to the owner");
        await using var db = fx.NewContext();
        var offset = await db.Transactions.Include(x => x.Category)
            .SingleAsync(x => x.UserId == t.Member && x.Description == TransactionService.ReconciliationDescription);
        offset.AmountMinor.Should().Be(30_000);
        offset.Category.Kind.Should().Be(CategoryKind.Expense);
        offset.CreatedByUserId.Should().Be(t.Owner);
        offset.Date.Should().Be(Today);
    }
}
