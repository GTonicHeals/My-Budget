using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MyBudget.Data;
using MyBudget.Features.Budgeting.Domain;
using MyBudget.Features.Savings.Domain;
using MyBudget.Features.Savings.Dtos;
using MyBudget.Features.Savings.Services;
using MyBudget.Tests.Infrastructure;

namespace MyBudget.Tests.Savings;

public class SavingsServiceTests(SqliteInMemoryFixture fx) : IClassFixture<SqliteInMemoryFixture>
{
    private static readonly DateTimeOffset Now = new(2026, 2, 10, 12, 0, 0, TimeSpan.Zero);
    private static DateOnly Today => DateOnly.FromDateTime(Now.UtcDateTime);

    private SavingsService NewService() => new(fx, new FixedTimeProvider(Now));

    private async Task SeedUserAsync(string userId)
    {
        await using var ctx = fx.NewContext();
        ctx.Users.Add(TestData.User(userId));
        await ctx.SaveChangesAsync();
    }

    // The balance invariant: a goal's stored balance is always the sum of its contribution rows.
    private async Task AssertBalanceEqualsContributionSumAsync(int goalId)
    {
        await using var ctx = fx.NewContext();
        var goal = await ctx.SavingsAccounts.SingleAsync(a => a.Id == goalId);
        var sum = await ctx.SavingsContributions.Where(c => c.SavingsAccountId == goalId).SumAsync(c => (long?)c.AmountMinor) ?? 0;
        goal.CurrentBalanceMinor.Should().Be(sum);
    }

    [Fact]
    public async Task Create_then_get_returns_zero_balance_and_progress()
    {
        const string user = "sv-create";
        await SeedUserAsync(user);
        var svc = NewService();

        var goal = await svc.CreateAccountAsync(user, new SavingsAccountInput("Emergency", Target: 1000m));

        var summaries = await svc.GetAccountsAsync(user);
        var s = summaries.Should().ContainSingle().Subject;
        s.Account.Id.Should().Be(goal.Id);
        s.IsOwned.Should().BeTrue();
        s.BalanceMinor.Should().Be(0);
        s.TargetMinor.Should().Be(100_000);
        s.Progress.Should().Be(0);
        s.RemainingMinor.Should().Be(100_000);
    }

    [Fact]
    public async Task Deposit_credits_balance_logs_contribution_and_mirrors_ledger_transfer()
    {
        const string user = "sv-deposit";
        await SeedUserAsync(user);
        var svc = NewService();
        var goal = await svc.CreateAccountAsync(user, new SavingsAccountInput("Vacation", Target: 500m));

        (await svc.DepositAsync(user, goal.Id, 200m, Today, note: "initial")).Should().BeTrue();

        await using var ctx = fx.NewContext();
        (await ctx.SavingsAccounts.SingleAsync(a => a.Id == goal.Id)).CurrentBalanceMinor.Should().Be(20_000);
        var contribution = await ctx.SavingsContributions.SingleAsync(c => c.SavingsAccountId == goal.Id);
        contribution.AmountMinor.Should().Be(20_000);
        contribution.Source.Should().Be(SavingsContributionSource.Manual);
        contribution.Note.Should().Be("initial");

        var category = await ctx.Categories.SingleAsync(c => c.UserId == user && c.Name == SavingsService.TransferCategoryName);
        category.Kind.Should().Be(CategoryKind.Expense);
        var ledger = await ctx.Transactions.SingleAsync(t => t.UserId == user);
        ledger.AmountMinor.Should().Be(20_000);
        ledger.CategoryId.Should().Be(category.Id);
        ledger.Type.Should().Be(TransactionType.Transfer);
        await AssertBalanceEqualsContributionSumAsync(goal.Id);
    }

    [Fact]
    public async Task Withdraw_decrements_balance_and_keeps_balance_equal_to_contribution_sum()
    {
        const string user = "sv-withdraw";
        await SeedUserAsync(user);
        var svc = NewService();
        var goal = await svc.CreateAccountAsync(user, new SavingsAccountInput("Buffer", Target: null));

        await svc.DepositAsync(user, goal.Id, 300m, Today);
        (await svc.WithdrawAsync(user, goal.Id, 120m, Today)).Should().BeTrue();

        await using var ctx = fx.NewContext();
        (await ctx.SavingsAccounts.SingleAsync(a => a.Id == goal.Id)).CurrentBalanceMinor.Should().Be(18_000);
        (await ctx.SavingsContributions.CountAsync(c => c.SavingsAccountId == goal.Id && c.AmountMinor == -12_000)).Should().Be(1);
        await AssertBalanceEqualsContributionSumAsync(goal.Id);
    }

    [Fact]
    public async Task Withdraw_more_than_the_goal_holds_is_allowed_and_the_balance_goes_negative()
    {
        // Pinned source behaviour: a manual withdrawal is neither clamped nor rejected.
        const string user = "sv-overdraw";
        await SeedUserAsync(user);
        var svc = NewService();
        var goal = await svc.CreateAccountAsync(user, new SavingsAccountInput("Small", Target: 100m));
        await svc.DepositAsync(user, goal.Id, 10m, Today);

        (await svc.WithdrawAsync(user, goal.Id, 25m, Today)).Should().BeTrue();

        await using var ctx = fx.NewContext();
        (await ctx.SavingsAccounts.SingleAsync(a => a.Id == goal.Id)).CurrentBalanceMinor.Should().Be(-1_500);
        await AssertBalanceEqualsContributionSumAsync(goal.Id);
        // Progress still reads in [0, 1] and remaining counts from the negative balance.
        var summary = (await svc.GetAccountsAsync(user)).Single();
        summary.Progress.Should().Be(0);
        summary.RemainingMinor.Should().Be(11_500);
    }

    [Fact]
    public async Task Non_positive_amount_is_rejected_and_changes_nothing()
    {
        const string user = "sv-zero";
        await SeedUserAsync(user);
        var svc = NewService();
        var goal = await svc.CreateAccountAsync(user, new SavingsAccountInput("Pot", Target: null));

        (await svc.DepositAsync(user, goal.Id, 0m, Today)).Should().BeFalse();
        (await svc.WithdrawAsync(user, goal.Id, -5m, Today)).Should().BeFalse();

        await using var ctx = fx.NewContext();
        (await ctx.SavingsContributions.CountAsync(c => c.SavingsAccountId == goal.Id)).Should().Be(0);
    }

    [Fact]
    public async Task Deposit_to_another_users_goal_is_rejected()
    {
        await SeedUserAsync("sv-owner");
        await SeedUserAsync("sv-intruder");
        var svc = NewService();
        var goal = await svc.CreateAccountAsync("sv-owner", new SavingsAccountInput("Private", Target: null));

        (await svc.DepositAsync("sv-intruder", goal.Id, 50m, Today)).Should().BeFalse();

        await using var ctx = fx.NewContext();
        (await ctx.SavingsAccounts.SingleAsync(a => a.Id == goal.Id)).CurrentBalanceMinor.Should().Be(0);
        (await ctx.SavingsContributions.CountAsync(c => c.SavingsAccountId == goal.Id)).Should().Be(0);
    }

    [Fact]
    public async Task Archived_goals_are_excluded_from_the_active_list_and_listed_as_archived()
    {
        const string user = "sv-archive";
        await SeedUserAsync(user);
        var svc = NewService();
        var goal = await svc.CreateAccountAsync(user, new SavingsAccountInput("Old goal", Target: null));

        (await svc.ArchiveAccountAsync(user, goal.Id)).Should().BeTrue();

        (await svc.GetAccountsAsync(user)).Should().BeEmpty();
        (await svc.GetArchivedAccountsAsync(user)).Should().ContainSingle(s => s.Account.Id == goal.Id);

        (await svc.RestoreAccountAsync(user, goal.Id)).Should().BeTrue();
        (await svc.GetAccountsAsync(user)).Should().ContainSingle(s => s.Account.Id == goal.Id);
    }

    [Fact]
    public async Task Goals_are_listed_by_name_and_only_for_their_owner()
    {
        await SeedUserAsync("sv-list-a");
        await SeedUserAsync("sv-list-b");
        var svc = NewService();
        await svc.CreateAccountAsync("sv-list-a", new SavingsAccountInput("Zoo", Target: null));
        await svc.CreateAccountAsync("sv-list-a", new SavingsAccountInput("Art", Target: null));
        await svc.CreateAccountAsync("sv-list-b", new SavingsAccountInput("Other", Target: null));

        (await svc.GetAccountsAsync("sv-list-a")).Select(s => s.Account.Name).Should().Equal("Art", "Zoo");
        (await svc.GetAccountsAsync("sv-list-b")).Select(s => s.Account.Name).Should().Equal("Other");
    }

    [Fact]
    public async Task Update_renames_and_retargets_only_the_owners_goal()
    {
        await SeedUserAsync("sv-upd-owner");
        await SeedUserAsync("sv-upd-other");
        var svc = NewService();
        var goal = await svc.CreateAccountAsync("sv-upd-owner", new SavingsAccountInput("Old", Target: 100m));

        (await svc.UpdateAccountAsync("sv-upd-other", goal.Id, new SavingsAccountInput("Hacked", null))).Should().BeFalse();
        (await svc.UpdateAccountAsync("sv-upd-owner", goal.Id, new SavingsAccountInput("  New  ", 250m))).Should().BeTrue();

        var s = (await svc.GetAccountsAsync("sv-upd-owner")).Single();
        s.Account.Name.Should().Be("New");
        s.TargetMinor.Should().Be(25_000);
    }

    [Fact]
    public async Task Contributions_of_a_foreign_goal_are_empty()
    {
        await SeedUserAsync("sv-hist-owner");
        await SeedUserAsync("sv-hist-other");
        var svc = NewService();
        var goal = await svc.CreateAccountAsync("sv-hist-owner", new SavingsAccountInput("Pot", Target: null));
        await svc.DepositAsync("sv-hist-owner", goal.Id, 10m, Today);

        (await svc.GetContributionsAsync("sv-hist-owner", goal.Id)).Should().ContainSingle();
        (await svc.GetContributionsAsync("sv-hist-other", goal.Id)).Should().BeEmpty();
    }

    [Fact]
    public async Task Delete_only_works_on_an_archived_goal_and_removes_contributions_and_mirror_rows()
    {
        const string user = "sv-delete";
        await SeedUserAsync(user);
        var svc = NewService();
        var keep = await svc.CreateAccountAsync(user, new SavingsAccountInput("Keep", Target: null));
        var drop = await svc.CreateAccountAsync(user, new SavingsAccountInput("Drop", Target: null));
        await svc.DepositAsync(user, keep.Id, 10m, Today);
        await svc.DepositAsync(user, drop.Id, 20m, Today);

        (await svc.DeleteAccountAsync(user, drop.Id)).Should().BeFalse("only an archived goal can be deleted");
        await svc.ArchiveAccountAsync(user, drop.Id);
        (await svc.DeleteAccountAsync(user, drop.Id)).Should().BeTrue();

        await using var ctx = fx.NewContext();
        (await ctx.SavingsAccounts.AnyAsync(a => a.Id == drop.Id)).Should().BeFalse();
        (await ctx.SavingsContributions.AnyAsync(c => c.SavingsAccountId == drop.Id)).Should().BeFalse();
        var mirrors = await ctx.Transactions.Where(t => t.UserId == user).ToListAsync();
        mirrors.Should().ContainSingle(t => t.Description!.EndsWith(": Keep"));
    }

    [Fact]
    public async Task Delete_of_another_users_archived_goal_is_refused()
    {
        await SeedUserAsync("sv-del-owner");
        await SeedUserAsync("sv-del-other");
        var svc = NewService();
        var goal = await svc.CreateAccountAsync("sv-del-owner", new SavingsAccountInput("Pot", Target: null));
        await svc.ArchiveAccountAsync("sv-del-owner", goal.Id);

        (await svc.DeleteAccountAsync("sv-del-other", goal.Id)).Should().BeFalse();

        await using var ctx = fx.NewContext();
        (await ctx.SavingsAccounts.AnyAsync(a => a.Id == goal.Id)).Should().BeTrue();
    }

    [Fact]
    public async Task Deposit_when_the_balance_changed_underneath_throws_a_concurrency_error_and_saves_nothing()
    {
        const string user = "sv-race";
        await SeedUserAsync(user);
        var goal = await NewService().CreateAccountAsync(user, new SavingsAccountInput("Race", Target: null));
        var rival = new BumpBalanceBeforeSave(fx, goal.Id);
        var svc = new SavingsService(new InterceptingFactory(fx, rival), new FixedTimeProvider(Now));

        var act = () => svc.DepositAsync(user, goal.Id, 10m, Today);

        await act.Should().ThrowAsync<DbUpdateConcurrencyException>();
        await using var ctx = fx.NewContext();
        (await ctx.SavingsAccounts.SingleAsync(a => a.Id == goal.Id)).CurrentBalanceMinor.Should().Be(777);
        (await ctx.SavingsContributions.CountAsync(c => c.SavingsAccountId == goal.Id)).Should().Be(0);
        (await ctx.Transactions.CountAsync(t => t.UserId == user)).Should().Be(0);
    }

    internal sealed class InterceptingFactory(SqliteInMemoryFixture inner, Microsoft.EntityFrameworkCore.Diagnostics.IInterceptor interceptor)
        : IDbContextFactory<AppDbContext>
    {
        public AppDbContext CreateDbContext() => inner.CreateDbContext(interceptor);
    }

    /// <summary>Changes the goal's stored balance from another connection just before the save, as a rival writer would.</summary>
    internal sealed class BumpBalanceBeforeSave(SqliteInMemoryFixture fx, int goalId)
        : Microsoft.EntityFrameworkCore.Diagnostics.SaveChangesInterceptor
    {
        public override async ValueTask<Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<int>> SavingChangesAsync(
            Microsoft.EntityFrameworkCore.Diagnostics.DbContextEventData eventData,
            Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<int> result, CancellationToken ct = default)
        {
            await using var rival = fx.NewContext();
            await rival.Database.ExecuteSqlRawAsync("UPDATE SavingsAccounts SET CurrentBalanceMinor = 777 WHERE Id = {0}", goalId);
            return result;
        }
    }
}
