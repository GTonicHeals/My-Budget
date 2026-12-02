using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MyBudget.Features.Debts.Domain;
using MyBudget.Features.Debts.Services;
using MyBudget.Features.Savings.Domain;
using MyBudget.Features.Savings.Dtos;
using MyBudget.Features.Savings.Services;
using MyBudget.Features.Sharing.Domain;
using MyBudget.Tests.Infrastructure;

namespace MyBudget.Tests.Savings;

/// <summary>
/// A savings goal or debt shared with a family member stays visible to them but is flagged not-owned, so it
/// stays out of that member's net-worth totals. The owner still sees it as owned.
/// </summary>
public class NetWorthIsolationTests(SqliteInMemoryFixture fx) : IClassFixture<SqliteInMemoryFixture>
{
    private static readonly DateTimeOffset Now = new(2026, 2, 10, 12, 0, 0, TimeSpan.Zero);
    private SavingsService NewService() => new(fx, new FixedTimeProvider(Now));
    private DebtService NewDebtService() => new(fx, new FixedTimeProvider(Now));

    [Fact]
    public async Task Shared_goal_is_visible_to_member_but_flagged_not_owned()
    {
        const string owner = "nw-owner";
        const string member = "nw-member";
        await using (var ctx = fx.NewContext())
        {
            ctx.Users.Add(TestData.User(owner));
            ctx.Users.Add(TestData.User(member));
            await ctx.SaveChangesAsync();
        }

        var svc = NewService();
        var goal = await svc.CreateAccountAsync(owner, new SavingsAccountInput("Joint fund", Target: 1000m));
        await svc.DepositAsync(owner, goal.Id, 500m, DateOnly.FromDateTime(Now.UtcDateTime));

        await using (var ctx = fx.NewContext())
        {
            ctx.SavingsAccountMembers.Add(new SavingsAccountMember
            {
                SavingsAccountId = goal.Id, UserId = member, Role = SavingsAccountRole.Editor, GrantedAt = Now,
            });
            await ctx.SaveChangesAsync();
        }

        var ownerView = await svc.GetAccountsAsync(owner);
        ownerView.Single(s => s.Account.Id == goal.Id).IsOwned.Should().BeTrue();
        ownerView.Where(s => s.IsOwned).Sum(s => s.BalanceMinor).Should().Be(50_000);

        var memberView = await svc.GetAccountsAsync(member);
        memberView.Should().Contain(s => s.Account.Id == goal.Id, "family members still see the goal");
        memberView.Single(s => s.Account.Id == goal.Id).IsOwned.Should().BeFalse();
        memberView.Where(s => s.IsOwned).Sum(s => s.BalanceMinor)
            .Should().Be(0, "shared funds belong to the owner's net worth, not the member's");
    }

    [Fact]
    public async Task Shared_debt_is_visible_to_member_but_flagged_not_owned()
    {
        const string owner = "nw-debt-owner";
        const string member = "nw-debt-member";
        await using (var ctx = fx.NewContext())
        {
            ctx.Users.Add(TestData.User(owner));
            ctx.Users.Add(TestData.User(member));
            await ctx.SaveChangesAsync();
        }
        var svc = NewDebtService();
        var debt = await svc.CreateDebtAsync(owner, new MyBudget.Features.Debts.Dtos.DebtInput("Car loan", 2_000m));
        await using (var ctx = fx.NewContext())
        {
            ctx.DebtMembers.Add(new DebtMember { DebtId = debt.Id, UserId = member, Role = DebtRole.Viewer, GrantedAt = Now });
            await ctx.SaveChangesAsync();
        }

        (await svc.GetDebtsAsync(owner)).Single(d => d.Debt.Id == debt.Id).IsOwned.Should().BeTrue();
        var memberView = await svc.GetDebtsAsync(member);
        memberView.Single(d => d.Debt.Id == debt.Id).IsOwned.Should().BeFalse();
        memberView.Where(d => d.IsOwned).Sum(d => d.BalanceMinor).Should().Be(0);
    }
}
