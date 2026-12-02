using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MyBudget.Features.Budgeting.Domain;
using MyBudget.Features.Budgeting.Services;
using MyBudget.Features.Savings.Domain;
using MyBudget.Features.Savings.Services;
using MyBudget.Features.Sharing.Domain;
using MyBudget.Tests.Infrastructure;

namespace MyBudget.Tests.Savings;

public class TransferServiceTests(SqliteInMemoryFixture fx) : IClassFixture<SqliteInMemoryFixture>
{
    private static readonly DateTimeOffset Now = new(2026, 3, 15, 12, 0, 0, TimeSpan.Zero);
    private static DateOnly Today => DateOnly.FromDateTime(Now.UtcDateTime);

    private TransferService NewService() => new(fx, new FixedTimeProvider(Now), new BudgetingService(fx, new FixedTimeProvider(Now)));

    private async Task SeedUserAsync(string userId)
    {
        await using var ctx = fx.NewContext();
        ctx.Users.Add(TestData.User(userId));
        await ctx.SaveChangesAsync();
    }

    // Seeds a goal whose opening balance is backed by one Manual contribution, so the balance invariant holds.
    private async Task<int> SeedGoalAsync(string userId, string name, long balanceMinor, bool archived = false)
    {
        await using var ctx = fx.NewContext();
        var goal = new SavingsAccount { UserId = userId, Name = name, CurrentBalanceMinor = balanceMinor, IsArchived = archived };
        ctx.SavingsAccounts.Add(goal);
        await ctx.SaveChangesAsync();
        if (balanceMinor != 0)
        {
            ctx.SavingsContributions.Add(new SavingsContribution
            {
                UserId = userId, SavingsAccountId = goal.Id, AmountMinor = balanceMinor, Date = Today,
                Source = SavingsContributionSource.Manual,
            });
            await ctx.SaveChangesAsync();
        }
        return goal.Id;
    }

    private async Task SeedLedgerRowAsync(string userId, string categoryName, CategoryKind kind, long amountMinor)
    {
        await using var ctx = fx.NewContext();
        var cat = new Category { UserId = userId, Name = categoryName, Kind = kind };
        ctx.Categories.Add(cat);
        await ctx.SaveChangesAsync();
        ctx.Transactions.Add(new Transaction { UserId = userId, CategoryId = cat.Id, AmountMinor = amountMinor, Date = Today });
        await ctx.SaveChangesAsync();
    }

    private Task SeedIncomeAsync(string userId, long amountMinor) => SeedLedgerRowAsync(userId, "Salary", CategoryKind.Income, amountMinor);

    private async Task AssertBalanceEqualsContributionSumAsync(params int[] goalIds)
    {
        await using var ctx = fx.NewContext();
        foreach (var id in goalIds)
        {
            var goal = await ctx.SavingsAccounts.SingleAsync(a => a.Id == id);
            var sum = await ctx.SavingsContributions.Where(c => c.SavingsAccountId == id).SumAsync(c => (long?)c.AmountMinor) ?? 0;
            goal.CurrentBalanceMinor.Should().Be(sum, $"goal {id} balance must equal its contribution sum");
        }
    }

    [Fact]
    public async Task Goal_to_goal_transfer_moves_funds_with_dual_entry_and_no_ledger_row()
    {
        const string user = "tr-move";
        await SeedUserAsync(user);
        var a = await SeedGoalAsync(user, "A", 30_000);
        var b = await SeedGoalAsync(user, "B", 0);

        await NewService().ExecuteSavingsTransferAsync(user, a, b, 100m, Today, "rainy day");

        await using var ctx = fx.NewContext();
        (await ctx.SavingsAccounts.SingleAsync(x => x.Id == a)).CurrentBalanceMinor.Should().Be(20_000);
        (await ctx.SavingsAccounts.SingleAsync(x => x.Id == b)).CurrentBalanceMinor.Should().Be(10_000);
        var legs = await ctx.SavingsContributions.Where(c => (c.SavingsAccountId == a || c.SavingsAccountId == b) && c.Source == SavingsContributionSource.Transfer).OrderBy(c => c.AmountMinor).ToListAsync();
        legs.Should().HaveCount(2);
        legs[0].AmountMinor.Should().Be(-10_000);
        legs[0].SavingsAccountId.Should().Be(a);
        legs[0].CounterpartyAccountId.Should().Be(b);
        legs[1].AmountMinor.Should().Be(10_000);
        legs[1].CounterpartyAccountId.Should().Be(a);
        legs.Should().AllSatisfy(l => l.Note.Should().Be("rainy day"));
        (await ctx.Transactions.CountAsync(t => t.UserId == user)).Should().Be(0);
        await AssertBalanceEqualsContributionSumAsync(a, b);
    }

    [Fact]
    public async Task Goal_to_goal_transfer_over_the_source_balance_is_rejected_not_clamped_and_changes_nothing()
    {
        // Pinned source behaviour: transferring more than the source goal holds is rejected, never clamped.
        const string user = "tr-insufficient";
        await SeedUserAsync(user);
        var a = await SeedGoalAsync(user, "A", 5_000);
        var b = await SeedGoalAsync(user, "B", 0);

        var act = () => NewService().ExecuteSavingsTransferAsync(user, a, b, 100m, Today);

        await act.Should().ThrowAsync<TransferException>().WithMessage("Insufficient funds in A. Available: $50.00.");
        await using var ctx = fx.NewContext();
        (await ctx.SavingsAccounts.SingleAsync(x => x.Id == a)).CurrentBalanceMinor.Should().Be(5_000);
        (await ctx.SavingsAccounts.SingleAsync(x => x.Id == b)).CurrentBalanceMinor.Should().Be(0);
        (await ctx.SavingsContributions.CountAsync(c => (c.SavingsAccountId == a || c.SavingsAccountId == b)
                                                         && c.Source == SavingsContributionSource.Transfer)).Should().Be(0);
    }

    [Fact]
    public async Task Transfer_rejects_a_non_positive_amount_the_same_goal_and_another_users_goal()
    {
        await SeedUserAsync("tr-owner");
        await SeedUserAsync("tr-other");
        var a = await SeedGoalAsync("tr-owner", "A", 10_000);
        var b = await SeedGoalAsync("tr-owner", "B", 0);
        var foreign = await SeedGoalAsync("tr-other", "X", 10_000);
        var svc = NewService();

        await ((Func<Task>)(() => svc.ExecuteSavingsTransferAsync("tr-owner", a, b, 0m, Today)))
            .Should().ThrowAsync<TransferException>().WithMessage("Enter a positive amount to transfer.");
        await ((Func<Task>)(() => svc.ExecuteSavingsTransferAsync("tr-owner", a, a, 10m, Today)))
            .Should().ThrowAsync<TransferException>().WithMessage("Choose two different accounts.");
        await ((Func<Task>)(() => svc.ExecuteSavingsTransferAsync("tr-owner", a, foreign, 10m, Today)))
            .Should().ThrowAsync<TransferException>().WithMessage("Destination account not found.");
        await ((Func<Task>)(() => svc.ExecuteSavingsTransferAsync("tr-owner", foreign, a, 10m, Today)))
            .Should().ThrowAsync<TransferException>().WithMessage("Source account not found.");

        await using var ctx = fx.NewContext();
        (await ctx.SavingsAccounts.Where(x => x.Id == a || x.Id == foreign).Select(x => x.CurrentBalanceMinor).ToListAsync())
            .Should().Equal(10_000, 10_000);
        (await ctx.SavingsContributions.CountAsync(c => (c.SavingsAccountId == a || c.SavingsAccountId == b || c.SavingsAccountId == foreign)
                                                         && c.Source == SavingsContributionSource.Transfer)).Should().Be(0);
    }

    [Fact]
    public async Task Transfer_from_or_to_an_archived_goal_is_rejected_and_changes_nothing()
    {
        const string user = "tr-archived";
        await SeedUserAsync(user);
        var live = await SeedGoalAsync(user, "Live", 10_000);
        var archived = await SeedGoalAsync(user, "Archived", 10_000, archived: true);
        await SeedIncomeAsync(user, 100_000);
        var svc = NewService();

        await ((Func<Task>)(() => svc.ExecuteSavingsTransferAsync(user, live, archived, 10m, Today)))
            .Should().ThrowAsync<TransferException>().WithMessage("Destination account not found.");
        await ((Func<Task>)(() => svc.ExecuteSavingsTransferAsync(user, archived, live, 10m, Today)))
            .Should().ThrowAsync<TransferException>().WithMessage("Source account not found.");
        await ((Func<Task>)(() => svc.AllocateFromCheckingAsync(user, archived, 10m, Today)))
            .Should().ThrowAsync<TransferException>().WithMessage("Destination account not found.");

        await using var ctx = fx.NewContext();
        (await ctx.SavingsAccounts.Where(x => x.Id == live || x.Id == archived).Select(x => x.CurrentBalanceMinor).ToListAsync())
            .Should().Equal(10_000, 10_000);
        (await ctx.Transactions.CountAsync(t => t.UserId == user && t.Type == TransactionType.Transfer)).Should().Be(0);
        await AssertBalanceEqualsContributionSumAsync(live, archived);
    }

    [Fact]
    public async Task Checking_balance_is_income_minus_expense_minus_allocations()
    {
        const string user = "tr-checking";
        await SeedUserAsync(user);
        await SeedIncomeAsync(user, 100_000);
        await SeedLedgerRowAsync(user, "Rent", CategoryKind.Expense, 30_000);
        var goal = await SeedGoalAsync(user, "Goal", 0);
        var svc = NewService();

        (await svc.GetCheckingBalanceMinorAsync(user)).Should().Be(70_000);

        await svc.AllocateFromCheckingAsync(user, goal, 200m, Today);
        (await svc.GetCheckingBalanceMinorAsync(user)).Should().Be(50_000);
    }

    [Fact]
    public async Task Checking_breakdown_exposes_income_expense_and_net_to_savings()
    {
        const string user = "tr-breakdown";
        await SeedUserAsync(user);
        await SeedIncomeAsync(user, 100_000);
        await SeedLedgerRowAsync(user, "Rent", CategoryKind.Expense, 30_000);
        var goal = await SeedGoalAsync(user, "Goal", 0);
        await NewService().AllocateFromCheckingAsync(user, goal, 200m, Today);

        var breakdown = await new BudgetingService(fx, new FixedTimeProvider(Now)).GetCheckingBreakdownAsync(user);

        breakdown.IncomeMinor.Should().Be(100_000);
        breakdown.ExpenseMinor.Should().Be(30_000);
        breakdown.NetToSavingsMinor.Should().Be(20_000);
        breakdown.CheckingMinor.Should().Be(50_000);
    }

    [Fact]
    public async Task Manual_deposits_and_reconcile_do_not_change_checking()
    {
        const string user = "tr-manual-neutral";
        await SeedUserAsync(user);
        await SeedIncomeAsync(user, 100_000);
        var goal = await SeedGoalAsync(user, "Goal", 0);
        var savings = new SavingsService(fx, new FixedTimeProvider(Now));

        await savings.DepositAsync(user, goal, 400m, Today);
        await savings.ReconcileAsync(user, goal, 900m, Today);

        (await NewService().GetCheckingBalanceMinorAsync(user)).Should().Be(100_000);
    }

    [Fact]
    public async Task Checking_to_goal_credits_the_goal_with_a_paycheck_free_income_allocation_and_a_transfer_row()
    {
        const string user = "tr-pool";
        await SeedUserAsync(user);
        await SeedIncomeAsync(user, 100_000);
        var goal = await SeedGoalAsync(user, "Goal", 0);

        await NewService().AllocateFromCheckingAsync(user, goal, 400m, Today, "from the pool");

        await using var ctx = fx.NewContext();
        (await ctx.SavingsAccounts.SingleAsync(a => a.Id == goal)).CurrentBalanceMinor.Should().Be(40_000);
        var contribution = await ctx.SavingsContributions.SingleAsync(c => c.SavingsAccountId == goal);
        contribution.Source.Should().Be(SavingsContributionSource.IncomeAllocation);
        contribution.SourceTransactionId.Should().BeNull();
        contribution.AmountMinor.Should().Be(40_000);
        contribution.Note.Should().Be("from the pool");

        var transfer = await ctx.Transactions.Include(t => t.Category)
            .SingleAsync(t => t.UserId == user && t.Type == TransactionType.Transfer);
        transfer.AmountMinor.Should().Be(40_000);
        transfer.Category.Name.Should().Be("Savings Transfer");
        transfer.Description.Should().Be("Allocated to savings: Goal");
        await AssertBalanceEqualsContributionSumAsync(goal);
    }

    [Fact]
    public async Task Checking_to_goal_over_the_checking_balance_is_rejected_not_clamped_and_changes_nothing()
    {
        // Pinned source behaviour: allocating more than Checking holds is rejected, never clamped.
        const string user = "tr-pool-over";
        await SeedUserAsync(user);
        await SeedIncomeAsync(user, 50_000);
        var goal = await SeedGoalAsync(user, "Goal", 0);

        await ((Func<Task>)(() => NewService().AllocateFromCheckingAsync(user, goal, 600m, Today)))
            .Should().ThrowAsync<TransferException>().WithMessage("Insufficient checking balance. Available: $500.00.");

        await using var ctx = fx.NewContext();
        (await ctx.SavingsAccounts.SingleAsync(a => a.Id == goal)).CurrentBalanceMinor.Should().Be(0);
        (await ctx.SavingsContributions.CountAsync(c => c.UserId == user)).Should().Be(0);
        (await ctx.Transactions.CountAsync(t => t.UserId == user && t.Type == TransactionType.Transfer)).Should().Be(0);
    }

    [Fact]
    public async Task Checking_to_goal_exactly_the_checking_balance_is_allowed()
    {
        const string user = "tr-pool-exact";
        await SeedUserAsync(user);
        await SeedIncomeAsync(user, 50_000);
        var goal = await SeedGoalAsync(user, "Goal", 0);
        var svc = NewService();

        await svc.AllocateFromCheckingAsync(user, goal, 500m, Today);

        (await svc.GetCheckingBalanceMinorAsync(user)).Should().Be(0);
    }

    [Fact]
    public async Task Checking_to_goal_rejects_a_non_positive_amount()
    {
        const string user = "tr-pool-zero";
        await SeedUserAsync(user);
        var goal = await SeedGoalAsync(user, "Goal", 0);

        await ((Func<Task>)(() => NewService().AllocateFromCheckingAsync(user, goal, 0m, Today)))
            .Should().ThrowAsync<TransferException>().WithMessage("Enter a positive amount to allocate.");
    }

    [Fact]
    public async Task Transfer_rows_are_excluded_from_the_monthly_report()
    {
        const string user = "tr-reports";
        await SeedUserAsync(user);
        await SeedIncomeAsync(user, 100_000);
        var goal = await SeedGoalAsync(user, "Goal", 0);
        await NewService().AllocateFromCheckingAsync(user, goal, 300m, Today);

        var report = await new BudgetingService(fx, new FixedTimeProvider(Now)).GetMonthlyReportAsync(user, Today.Year, Today.Month);

        report.Where(r => r.Kind == CategoryKind.Income).Sum(r => r.SpentMinor).Should().Be(100_000);
        report.Where(r => r.Kind == CategoryKind.Expense).Sum(r => r.SpentMinor).Should().Be(0);
    }

    [Fact]
    public async Task Transfer_destinations_are_the_callers_own_active_goals_by_name()
    {
        await SeedUserAsync("tr-dest");
        await SeedUserAsync("tr-dest-other");
        await SeedGoalAsync("tr-dest", "Zoo", 0);
        await SeedGoalAsync("tr-dest", "Art", 0);
        await SeedGoalAsync("tr-dest", "Old", 0, archived: true);
        await SeedGoalAsync("tr-dest-other", "Theirs", 0);

        var dests = await NewService().GetTransferDestinationsAsync("tr-dest");

        dests.Select(d => d.Account.Name).Should().Equal("Art", "Zoo");
        dests.Should().AllSatisfy(d => { d.IsOwned.Should().BeTrue(); d.OwnerDisplayName.Should().BeNull(); });
    }

    [Fact]
    public async Task Transfer_when_a_balance_changed_underneath_throws_a_concurrency_error_and_rolls_back()
    {
        const string user = "tr-race";
        await SeedUserAsync(user);
        var a = await SeedGoalAsync(user, "A", 30_000);
        var b = await SeedGoalAsync(user, "B", 0);
        var svc = new TransferService(
            new SavingsServiceTests.InterceptingFactory(fx, new SavingsServiceTests.BumpBalanceBeforeSave(fx, a)),
            new FixedTimeProvider(Now), new BudgetingService(fx, new FixedTimeProvider(Now)));

        var act = () => svc.ExecuteSavingsTransferAsync(user, a, b, 100m, Today);

        await act.Should().ThrowAsync<DbUpdateConcurrencyException>();
        await using var ctx = fx.NewContext();
        (await ctx.SavingsAccounts.SingleAsync(x => x.Id == b)).CurrentBalanceMinor.Should().Be(0);
        (await ctx.SavingsContributions.CountAsync(c => (c.SavingsAccountId == a || c.SavingsAccountId == b)
                                                         && c.Source == SavingsContributionSource.Transfer)).Should().Be(0);
    }

    // ----- Shared goals (family members) -----

    private async Task GrantMembershipAsync(string memberUserId, int accountId, SavingsAccountRole role = SavingsAccountRole.Editor)
    {
        await using var ctx = fx.NewContext();
        ctx.SavingsAccountMembers.Add(new SavingsAccountMember
        {
            SavingsAccountId = accountId, UserId = memberUserId, Role = role, GrantedAt = Now,
        });
        await ctx.SaveChangesAsync();
    }

    [Fact]
    public async Task Savings_transfer_to_shared_destination_owned_by_another_user_succeeds()
    {
        const string acting = "tr-cross-actor";
        const string partner = "tr-cross-partner";
        await SeedUserAsync(acting);
        await SeedUserAsync(partner);
        var mine = await SeedGoalAsync(acting, "Mine", 30_000);
        var theirs = await SeedGoalAsync(partner, "Partner goal", 0);
        await GrantMembershipAsync(acting, theirs);
        var svc = NewService();

        await svc.ExecuteSavingsTransferAsync(acting, mine, theirs, 100m, Today, "split");

        await using var ctx = fx.NewContext();
        (await ctx.SavingsAccounts.SingleAsync(x => x.Id == mine)).CurrentBalanceMinor.Should().Be(20_000);
        (await ctx.SavingsAccounts.SingleAsync(x => x.Id == theirs)).CurrentBalanceMinor.Should().Be(10_000);
        (await ctx.SavingsContributions.Where(c => c.SavingsAccountId == theirs && c.Source == SavingsContributionSource.Transfer).ToListAsync())
            .Should().ContainSingle().Which.UserId.Should().Be(acting, "the acting member files the leg");
        await AssertBalanceEqualsContributionSumAsync(mine, theirs);
    }

    [Fact]
    public async Task Allocate_from_checking_to_shared_destination_succeeds()
    {
        const string acting = "tr-alloc-actor";
        const string partner = "tr-alloc-partner";
        await SeedUserAsync(acting);
        await SeedUserAsync(partner);
        await SeedIncomeAsync(acting, 100_000);
        var theirs = await SeedGoalAsync(partner, "Joint vacation", 0);
        await GrantMembershipAsync(acting, theirs);
        var svc = NewService();

        await svc.AllocateFromCheckingAsync(acting, theirs, 250m, Today);

        await using var ctx = fx.NewContext();
        (await ctx.SavingsAccounts.SingleAsync(a => a.Id == theirs)).CurrentBalanceMinor.Should().Be(25_000);
        (await svc.GetCheckingBalanceMinorAsync(acting)).Should().Be(75_000, "the actor's Checking pays for it");
        (await svc.GetCheckingBalanceMinorAsync(partner)).Should().Be(0, "the owner's Checking is untouched");
    }

    [Fact]
    public async Task GetTransferDestinations_includes_shared_goals_with_owner_display_name()
    {
        const string acting = "tr-dest-actor";
        const string partner = "tr-dest-partner";
        await SeedUserAsync(acting);
        await using (var ctx = fx.NewContext())
        {
            var p = TestData.User(partner);
            p.DisplayName = "Pat";
            ctx.Users.Add(p);
            await ctx.SaveChangesAsync();
        }
        var mine = await SeedGoalAsync(acting, "Mine", 0);
        var theirs = await SeedGoalAsync(partner, "Pat's goal", 0);
        await GrantMembershipAsync(acting, theirs);
        var svc = NewService();

        var dests = await svc.GetTransferDestinationsAsync(acting);

        dests.Should().HaveCount(2);
        dests.Single(d => d.Account.Id == mine).Should().Match<MyBudget.Features.Savings.Dtos.TransferDestination>(
            d => d.IsOwned && d.OwnerDisplayName == null);
        var shared = dests.Single(d => d.Account.Id == theirs);
        shared.IsOwned.Should().BeFalse();
        shared.OwnerDisplayName.Should().Be("Pat");
    }

    [Theory]
    [InlineData(null, "pat.private@example.test", "pat.private")]
    [InlineData("   ", "pat.private@example.test", "pat.private")]
    [InlineData(null, "@example.test", "Member")]
    [InlineData(null, null, "Member")]
    public async Task GetTransferDestinations_owner_name_never_shows_an_email(string? displayName, string? email, string expected)
    {
        var acting = "tr-dest-noname-actor-" + Guid.NewGuid().ToString("N");
        var partner = "tr-dest-noname-partner-" + Guid.NewGuid().ToString("N");
        await SeedUserAsync(acting);
        await using (var ctx = fx.NewContext())
        {
            var p = TestData.User(partner);
            p.DisplayName = displayName;
            p.Email = email;
            p.NormalizedEmail = email?.ToUpperInvariant();
            ctx.Users.Add(p);
            await ctx.SaveChangesAsync();
        }
        var theirs = await SeedGoalAsync(partner, "Their goal", 0);
        await GrantMembershipAsync(acting, theirs);

        var shared = (await NewService().GetTransferDestinationsAsync(acting)).Single(d => d.Account.Id == theirs);

        shared.OwnerDisplayName.Should().Be(expected).And.NotContain("@");
    }

    [Fact]
    public async Task GetTransferDestinations_leaves_out_archived_shared_goals_and_strangers_goals()
    {
        const string acting = "tr-dest-arch";
        const string partner = "tr-dest-arch-partner";
        await SeedUserAsync(acting);
        await SeedUserAsync(partner);
        var archived = await SeedGoalAsync(partner, "Old", 0, archived: true);
        await SeedGoalAsync(partner, "Unshared", 0);
        await GrantMembershipAsync(acting, archived);
        var svc = NewService();

        (await svc.GetTransferDestinationsAsync(acting)).Should().BeEmpty();
    }

    [Fact]
    public async Task Savings_transfer_to_viewer_destination_is_rejected()
    {
        const string acting = "tr-viewer-actor";
        const string partner = "tr-viewer-partner";
        await SeedUserAsync(acting);
        await SeedUserAsync(partner);
        var mine = await SeedGoalAsync(acting, "Mine", 30_000);
        var theirs = await SeedGoalAsync(partner, "Partner goal", 0);
        await GrantMembershipAsync(acting, theirs, SavingsAccountRole.Viewer);
        var svc = NewService();

        // A Viewer can see the goal but not write to it: the same "destination not found" as any other
        // goal the caller can't fund.
        await ((Func<Task>)(() => svc.ExecuteSavingsTransferAsync(acting, mine, theirs, 50m, Today)))
            .Should().ThrowAsync<TransferException>().WithMessage("*Destination*");
        // Nor can a Viewer move money out of it.
        await ((Func<Task>)(() => svc.ExecuteSavingsTransferAsync(acting, theirs, mine, 50m, Today)))
            .Should().ThrowAsync<TransferException>().WithMessage("*Source*");

        await using var ctx = fx.NewContext();
        (await ctx.SavingsAccounts.SingleAsync(x => x.Id == mine)).CurrentBalanceMinor.Should().Be(30_000);
        (await ctx.SavingsAccounts.SingleAsync(x => x.Id == theirs)).CurrentBalanceMinor.Should().Be(0);
    }

    [Fact]
    public async Task GetTransferDestinations_excludes_viewer_grants()
    {
        const string acting = "tr-viewer-dest";
        const string partner = "tr-viewer-dest-partner";
        await SeedUserAsync(acting);
        await SeedUserAsync(partner);
        var mine = await SeedGoalAsync(acting, "Mine", 0);
        var theirs = await SeedGoalAsync(partner, "Partner goal", 0);
        await GrantMembershipAsync(acting, theirs, SavingsAccountRole.Viewer);
        var svc = NewService();

        var dests = await svc.GetTransferDestinationsAsync(acting);

        dests.Should().ContainSingle(d => d.Account.Id == mine);
        dests.Should().NotContain(d => d.Account.Id == theirs);
    }

    [Fact]
    public async Task Allocate_from_checking_to_viewer_destination_is_rejected_without_touching_checking()
    {
        const string acting = "tr-alloc-viewer-actor";
        const string partner = "tr-alloc-viewer-partner";
        await SeedUserAsync(acting);
        await SeedUserAsync(partner);
        await SeedIncomeAsync(acting, 100_000);
        var theirs = await SeedGoalAsync(partner, "Partner goal", 0);
        await GrantMembershipAsync(acting, theirs, SavingsAccountRole.Viewer);
        var svc = NewService();
        var checkingBefore = await svc.GetCheckingBalanceMinorAsync(acting);

        await ((Func<Task>)(() => svc.AllocateFromCheckingAsync(acting, theirs, 250m, Today)))
            .Should().ThrowAsync<TransferException>().WithMessage("*Destination*");

        (await svc.GetCheckingBalanceMinorAsync(acting)).Should().Be(checkingBefore);
        await using var ctx = fx.NewContext();
        (await ctx.SavingsAccounts.SingleAsync(a => a.Id == theirs)).CurrentBalanceMinor.Should().Be(0);
        (await ctx.SavingsContributions.AnyAsync(c => c.SavingsAccountId == theirs)).Should().BeFalse();
        (await ctx.Transactions.AnyAsync(t => t.UserId == acting && t.Type == TransactionType.Transfer)).Should().BeFalse();
    }

    [Fact]
    public async Task A_member_revoked_mid_session_can_no_longer_transfer_into_the_goal()
    {
        const string acting = "tr-revoked-actor";
        const string partner = "tr-revoked-partner";
        await SeedUserAsync(acting);
        await SeedUserAsync(partner);
        var mine = await SeedGoalAsync(acting, "Mine", 30_000);
        var theirs = await SeedGoalAsync(partner, "Partner goal", 0);
        await GrantMembershipAsync(acting, theirs);
        var svc = NewService();
        await svc.ExecuteSavingsTransferAsync(acting, mine, theirs, 10m, Today);

        await using (var ctx = fx.NewContext())
        {
            ctx.SavingsAccountMembers.RemoveRange(ctx.SavingsAccountMembers.Where(m => m.SavingsAccountId == theirs));
            await ctx.SaveChangesAsync();
        }

        await ((Func<Task>)(() => svc.ExecuteSavingsTransferAsync(acting, mine, theirs, 10m, Today)))
            .Should().ThrowAsync<TransferException>().WithMessage("*Destination*");
        (await svc.GetTransferDestinationsAsync(acting)).Should().ContainSingle(d => d.Account.Id == mine);
    }
}
