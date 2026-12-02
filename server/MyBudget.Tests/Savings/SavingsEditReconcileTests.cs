using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MyBudget.Features.Budgeting.Domain;
using MyBudget.Features.Savings.Domain;
using MyBudget.Features.Savings.Dtos;
using MyBudget.Features.Savings.Services;
using MyBudget.Tests.Infrastructure;

namespace MyBudget.Tests.Savings;

/// <summary>Editing manual deposits and withdrawals in place, and the reconcile true-up.</summary>
public class SavingsEditReconcileTests(SqliteInMemoryFixture fx) : IClassFixture<SqliteInMemoryFixture>
{
    private static readonly DateTimeOffset Now = new(2026, 2, 10, 12, 0, 0, TimeSpan.Zero);
    private static DateOnly Today => DateOnly.FromDateTime(Now.UtcDateTime);
    private SavingsService NewService() => new(fx, new FixedTimeProvider(Now));

    private async Task SeedUserAsync(string userId)
    {
        await using var ctx = fx.NewContext();
        if (!await ctx.Users.AnyAsync(u => u.Id == userId))
            ctx.Users.Add(TestData.User(userId));
        await ctx.SaveChangesAsync();
    }

    private async Task AssertBalanceEqualsContributionSumAsync(int goalId)
    {
        await using var ctx = fx.NewContext();
        var goal = await ctx.SavingsAccounts.SingleAsync(a => a.Id == goalId);
        var sum = await ctx.SavingsContributions.Where(c => c.SavingsAccountId == goalId).SumAsync(c => (long?)c.AmountMinor) ?? 0;
        goal.CurrentBalanceMinor.Should().Be(sum);
    }

    private async Task<int> OnlyContributionIdAsync(int goalId)
    {
        await using var ctx = fx.NewContext();
        return (await ctx.SavingsContributions.SingleAsync(c => c.SavingsAccountId == goalId)).Id;
    }

    [Fact]
    public async Task Edit_contribution_changes_amount_rebalances_and_repoints_the_mirror()
    {
        const string user = "sve-edit";
        await SeedUserAsync(user);
        var svc = NewService();
        var goal = await svc.CreateAccountAsync(user, new SavingsAccountInput("Trip", Target: null));
        await svc.DepositAsync(user, goal.Id, 200m, Today, note: "oops typo");
        var id = await OnlyContributionIdAsync(goal.Id);

        (await svc.UpdateContributionAsync(user, id, 250m, Today, isWithdrawal: false, note: "fixed")).Should().BeTrue();

        await using var verify = fx.NewContext();
        (await verify.SavingsAccounts.SingleAsync(a => a.Id == goal.Id)).CurrentBalanceMinor.Should().Be(25_000);
        var c = await verify.SavingsContributions.SingleAsync(x => x.Id == id);
        c.AmountMinor.Should().Be(25_000);
        c.Note.Should().Be("fixed");
        var mirror = await verify.Transactions.SingleAsync(
            t => t.UserId == user && t.Type == TransactionType.Transfer && t.Description!.EndsWith("Trip"));
        mirror.AmountMinor.Should().Be(25_000);
        await AssertBalanceEqualsContributionSumAsync(goal.Id);
    }

    [Fact]
    public async Task Edit_contribution_can_flip_a_deposit_into_a_withdrawal()
    {
        const string user = "sve-flip";
        await SeedUserAsync(user);
        var svc = NewService();
        var goal = await svc.CreateAccountAsync(user, new SavingsAccountInput("Pot", Target: null));
        await svc.DepositAsync(user, goal.Id, 200m, Today);
        var id = await OnlyContributionIdAsync(goal.Id);

        (await svc.UpdateContributionAsync(user, id, 50m, Today, isWithdrawal: true, note: null)).Should().BeTrue();

        await using var verify = fx.NewContext();
        (await verify.SavingsAccounts.SingleAsync(a => a.Id == goal.Id)).CurrentBalanceMinor.Should().Be(-5_000);
        (await verify.SavingsContributions.SingleAsync(x => x.Id == id)).AmountMinor.Should().Be(-5_000);
        (await verify.Transactions.SingleAsync(t => t.UserId == user)).Description.Should().StartWith("Withdrawal from");
        await AssertBalanceEqualsContributionSumAsync(goal.Id);
    }

    [Fact]
    public async Task Edit_contribution_with_a_non_positive_amount_is_rejected()
    {
        const string user = "sve-zero";
        await SeedUserAsync(user);
        var svc = NewService();
        var goal = await svc.CreateAccountAsync(user, new SavingsAccountInput("Pot", Target: null));
        await svc.DepositAsync(user, goal.Id, 100m, Today);
        var id = await OnlyContributionIdAsync(goal.Id);

        (await svc.UpdateContributionAsync(user, id, 0m, Today, isWithdrawal: false, note: null)).Should().BeFalse();

        await AssertBalanceEqualsContributionSumAsync(goal.Id);
    }

    [Fact]
    public async Task Edit_contribution_rejects_system_rows()
    {
        const string user = "sve-guard";
        await SeedUserAsync(user);
        var svc = NewService();
        var goal = await svc.CreateAccountAsync(user, new SavingsAccountInput("Pot", Target: null));
        await svc.ReconcileAsync(user, goal.Id, 80m, Today);
        var id = await OnlyContributionIdAsync(goal.Id);

        (await svc.UpdateContributionAsync(user, id, 99m, Today, isWithdrawal: false, note: null)).Should().BeFalse();

        await using var verify = fx.NewContext();
        (await verify.SavingsAccounts.SingleAsync(a => a.Id == goal.Id)).CurrentBalanceMinor.Should().Be(8_000);
    }

    [Fact]
    public async Task Edit_contribution_of_another_users_goal_is_rejected_and_changes_nothing()
    {
        await SeedUserAsync("sve-owner");
        await SeedUserAsync("sve-intruder");
        var svc = NewService();
        var goal = await svc.CreateAccountAsync("sve-owner", new SavingsAccountInput("Private", Target: null));
        await svc.DepositAsync("sve-owner", goal.Id, 100m, Today);
        var id = await OnlyContributionIdAsync(goal.Id);

        (await svc.UpdateContributionAsync("sve-intruder", id, 999m, Today, isWithdrawal: false, note: null)).Should().BeFalse();

        await using var verify = fx.NewContext();
        (await verify.SavingsContributions.SingleAsync(x => x.Id == id)).AmountMinor.Should().Be(10_000);
        await AssertBalanceEqualsContributionSumAsync(goal.Id);
    }

    [Fact]
    public async Task Reconcile_posts_a_signed_reconciliation_row_without_a_mirror_and_sets_the_balance()
    {
        const string user = "sve-recon";
        await SeedUserAsync(user);
        var svc = NewService();
        var goal = await svc.CreateAccountAsync(user, new SavingsAccountInput("Pot", Target: null));
        await svc.DepositAsync(user, goal.Id, 100m, Today);

        (await svc.ReconcileAsync(user, goal.Id, 150m, Today)).Should().BeTrue();
        (await svc.ReconcileAsync(user, goal.Id, 30m, Today)).Should().BeTrue();

        await using var verify = fx.NewContext();
        (await verify.SavingsAccounts.SingleAsync(a => a.Id == goal.Id)).CurrentBalanceMinor.Should().Be(3_000);
        var rows = await verify.SavingsContributions
            .Where(c => c.SavingsAccountId == goal.Id && c.Source == SavingsContributionSource.Reconciliation)
            .OrderBy(c => c.Id).Select(c => c.AmountMinor).ToListAsync();
        rows.Should().Equal(5_000, -12_000);
        // Only the deposit's mirror remains: a reconcile is not a Checking movement.
        (await verify.Transactions.CountAsync(t => t.UserId == user && t.Type == TransactionType.Transfer)).Should().Be(1);
        await AssertBalanceEqualsContributionSumAsync(goal.Id);
    }

    [Fact]
    public async Task Reconcile_to_a_negative_actual_balance_clamps_the_goal_to_zero()
    {
        // Pinned source behaviour: a goal is never reconciled below zero; the figure is clamped, not rejected.
        const string user = "sve-clamp";
        await SeedUserAsync(user);
        var svc = NewService();
        var goal = await svc.CreateAccountAsync(user, new SavingsAccountInput("Pot", Target: null));
        await svc.DepositAsync(user, goal.Id, 40m, Today);

        (await svc.ReconcileAsync(user, goal.Id, -25m, Today)).Should().BeTrue();

        await using var verify = fx.NewContext();
        (await verify.SavingsAccounts.SingleAsync(a => a.Id == goal.Id)).CurrentBalanceMinor.Should().Be(0);
        (await verify.SavingsContributions.SingleAsync(c => c.Source == SavingsContributionSource.Reconciliation && c.SavingsAccountId == goal.Id))
            .AmountMinor.Should().Be(-4_000);
        await AssertBalanceEqualsContributionSumAsync(goal.Id);
    }

    [Fact]
    public async Task Reconcile_with_no_variance_posts_nothing()
    {
        const string user = "sve-noop";
        await SeedUserAsync(user);
        var svc = NewService();
        var goal = await svc.CreateAccountAsync(user, new SavingsAccountInput("Pot", Target: null));
        await svc.DepositAsync(user, goal.Id, 100m, Today);

        (await svc.ReconcileAsync(user, goal.Id, 100m, Today)).Should().BeTrue();

        await using var verify = fx.NewContext();
        (await verify.SavingsContributions.CountAsync(c => c.SavingsAccountId == goal.Id && c.Source == SavingsContributionSource.Reconciliation))
            .Should().Be(0);
    }

    [Fact]
    public async Task Reconcile_of_another_users_goal_is_rejected()
    {
        await SeedUserAsync("sve-rc-owner");
        await SeedUserAsync("sve-rc-other");
        var svc = NewService();
        var goal = await svc.CreateAccountAsync("sve-rc-owner", new SavingsAccountInput("Pot", Target: null));

        (await svc.ReconcileAsync("sve-rc-other", goal.Id, 500m, Today)).Should().BeFalse();

        await using var verify = fx.NewContext();
        (await verify.SavingsAccounts.SingleAsync(a => a.Id == goal.Id)).CurrentBalanceMinor.Should().Be(0);
    }
}
