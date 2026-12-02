using FluentAssertions;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MyBudget.Data;
using MyBudget.Features.Budgeting.Domain;
using MyBudget.Features.Budgeting.Services;
using MyBudget.Features.Debts.Domain;
using MyBudget.Features.Savings.Domain;
using MyBudget.Features.Sharing.Domain;
using MyBudget.Features.Sharing.Services;
using MyBudget.Tests.Infrastructure;

namespace MyBudget.Tests.Api;

/// <summary>
/// Deleting an account never changes what a surviving user sees: each survivor's goal and debt balances still equal
/// their history (same rows, same sum), and each survivor's Checking total is unchanged. Runs the real deletion path
/// (<see cref="AccountDeletionService"/>, which DeletePersonalData calls) against the migrated schema, so the cascade
/// and SetNull foreign keys really fire.
/// </summary>
public sealed class AccountDeletionSurvivorTests : IDisposable
{
    private static readonly DateOnly Day = new(2026, 11, 3);
    private readonly ApiTestHost H = new(createSchema: true);

    public void Dispose() => H.Dispose();

    private sealed record Snapshot(
        IReadOnlyDictionary<string, long> Checking,
        IReadOnlyDictionary<int, (long Balance, long HistorySum, int Rows)> Goals,
        IReadOnlyDictionary<int, (long Balance, long PaymentSum, int Rows)> Debts);

    /// <summary>The survivor-visible totals: Checking per user, and each goal's/debt's balance against its history.</summary>
    private async Task<Snapshot> SnapshotAsync(params string[] survivors)
    {
        var checking = new Dictionary<string, long>();
        using (var scope = H.Services.CreateScope())
        {
            var budgeting = scope.ServiceProvider.GetRequiredService<BudgetingService>();
            foreach (var s in survivors)
                checking[s] = await budgeting.GetCheckingBalanceMinorAsync(s);
        }
        var goals = await H.QueryAsync(db => db.SavingsAccounts.Where(a => survivors.Contains(a.UserId))
            .Select(a => new { a.Id, a.CurrentBalanceMinor, Sum = a.Contributions.Sum(c => c.AmountMinor), Rows = a.Contributions.Count() })
            .ToDictionaryAsync(a => a.Id, a => (a.CurrentBalanceMinor, a.Sum, a.Rows)));
        var debts = await H.QueryAsync(db => db.Debts.Where(d => survivors.Contains(d.UserId))
            .Select(d => new { d.Id, d.CurrentBalanceMinor, Sum = d.Payments.Sum(p => p.AmountMinor), Rows = d.Payments.Count() })
            .ToDictionaryAsync(d => d.Id, d => (d.CurrentBalanceMinor, d.Sum, d.Rows)));
        return new Snapshot(checking, goals, debts);
    }

    private static void ShouldMatch(Snapshot after, Snapshot before)
    {
        after.Checking.Should().BeEquivalentTo(before.Checking, "a survivor's Checking total never moves");
        after.Goals.Should().BeEquivalentTo(before.Goals, "a survivor's goals keep their balance and whole history");
        after.Debts.Should().BeEquivalentTo(before.Debts, "a survivor's debts keep their balance and whole history");
    }

    private async Task<IdentityResult> DeleteAsync(string userId)
    {
        using var scope = H.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        var user = await users.FindByIdAsync(userId);
        return await scope.ServiceProvider.GetRequiredService<AccountDeletionService>().DeleteAsync(user!);
    }

    private static Transaction Income(string userId, Category salary, long minor) =>
        new() { UserId = userId, Category = salary, AmountMinor = minor, Date = Day };

    private static SavingsContribution Leg(string filer, SavingsAccount goal, long minor, SavingsContributionSource source,
        string? ledger = null) =>
        new() { UserId = filer, SavingsAccount = goal, AmountMinor = minor, Date = Day, Source = source, LedgerUserId = ledger };

    [Fact]
    public async Task Deleting_a_member_keeps_the_owners_goal_and_debt_history_and_everyones_Checking()
    {
        const string owner = "adel-a-owner", member = "adel-a-member";
        int ownerGoal = 0, ownerDebt = 0;
        await H.SeedAsync(async db =>
        {
            db.Users.AddRange(TestData.User(owner), TestData.User(member));
            var oSalary = new Category { UserId = owner, Name = "Salary", Kind = CategoryKind.Income };
            var mSalary = new Category { UserId = member, Name = "Salary", Kind = CategoryKind.Income };
            db.Transactions.AddRange(Income(owner, oSalary, 100_000), Income(member, mSalary, 80_000));

            var goal = new SavingsAccount { UserId = owner, Name = "Trip", CurrentBalanceMinor = 10_000 + 25_000 + 4_000 };
            var membersGoal = new SavingsAccount { UserId = member, Name = "Member pot", CurrentBalanceMinor = 7_000 };
            db.SavingsContributions.AddRange(
                Leg(owner, goal, 10_000, SavingsContributionSource.IncomeAllocation),
                Leg(member, goal, 25_000, SavingsContributionSource.IncomeAllocation),   // drawn on the member's Checking
                Leg(member, goal, 4_000, SavingsContributionSource.Manual),
                Leg(owner, membersGoal, 7_000, SavingsContributionSource.IncomeAllocation));  // the owner funded the member's goal

            var debt = new Debt { UserId = owner, Name = "Car", OriginalPrincipalMinor = 100_000, CurrentBalanceMinor = 100_000 - 3_000 - 6_000 };
            db.DebtPayments.AddRange(
                new DebtPayment { UserId = owner, Debt = debt, AmountMinor = 3_000, Date = Day, Source = DebtPaymentSource.Manual },
                new DebtPayment { UserId = member, Debt = debt, AmountMinor = 6_000, Date = Day, Source = DebtPaymentSource.Manual });
            await db.SaveChangesAsync();
            db.SavingsAccountMembers.Add(new SavingsAccountMember { SavingsAccountId = goal.Id, UserId = member, Role = SavingsAccountRole.Editor, GrantedAt = DateTimeOffset.UnixEpoch });
            db.DebtMembers.Add(new DebtMember { DebtId = debt.Id, UserId = member, Role = DebtRole.Editor, GrantedAt = DateTimeOffset.UnixEpoch });
            await db.SaveChangesAsync();
            ownerGoal = goal.Id;
            ownerDebt = debt.Id;
        });
        var before = await SnapshotAsync(owner);
        before.Checking[owner].Should().Be(100_000 - 10_000 - 7_000);
        before.Goals[ownerGoal].Should().Be((39_000L, 39_000L, 3));
        before.Debts[ownerDebt].Should().Be((91_000L, 9_000L, 2));

        (await DeleteAsync(member)).Succeeded.Should().BeTrue();

        ShouldMatch(await SnapshotAsync(owner), before);
        (await H.QueryAsync(db => db.SavingsContributions.Where(c => c.SavingsAccountId == ownerGoal).Select(c => c.UserId).Distinct().ToListAsync()))
            .Should().Equal(owner);
        (await H.QueryAsync(db => db.DebtPayments.Where(p => p.DebtId == ownerDebt).Select(p => p.UserId).Distinct().ToListAsync()))
            .Should().Equal(owner);
    }

    [Fact]
    public async Task Deleting_the_joint_partner_keeps_the_ledger_users_Checking_and_goals()
    {
        var j = await JointSeed.SeedActiveAsync(H, "adel-b");
        int ledgerGoal = 0;
        await H.SeedAsync(async db =>
        {
            var salary = await db.Categories.SingleAsync(c => c.Id == j.SalaryId);
            db.Transactions.Add(Income(j.Ledger, salary, 100_000));
            var partnerGoal = new SavingsAccount { UserId = j.Partner, Name = "Partner pot", CurrentBalanceMinor = 20_000 };
            var goal = new SavingsAccount { UserId = j.Ledger, Name = "House", CurrentBalanceMinor = 20_000 };
            db.SavingsContributions.AddRange(
                // Joint-era legs: the partner drew on the joint (ledger) Checking.
                Leg(j.Partner, partnerGoal, 20_000, SavingsContributionSource.IncomeAllocation, ledger: j.Ledger),
                Leg(j.Partner, goal, 15_000, SavingsContributionSource.IncomeAllocation, ledger: j.Ledger),
                Leg(j.Ledger, goal, 5_000, SavingsContributionSource.IncomeAllocation));
            await db.SaveChangesAsync();
            ledgerGoal = goal.Id;
        });
        var before = await SnapshotAsync(j.Ledger, j.Stranger);
        before.Checking[j.Ledger].Should().Be(100_000 - 40_000);

        (await DeleteAsync(j.Partner)).Succeeded.Should().BeTrue();

        ShouldMatch(await SnapshotAsync(j.Ledger, j.Stranger), before);
        (await H.QueryAsync(db => db.JointBudgets.AnyAsync())).Should().BeFalse();
        (await H.QueryAsync(db => db.SavingsContributions.CountAsync(c => c.SavingsAccountId == ledgerGoal))).Should().Be(2);
    }

    [Fact]
    public async Task Deleting_the_ledger_user_keeps_the_partners_Checking_and_goals()
    {
        var j = await JointSeed.SeedActiveAsync(H, "adel-c");
        int partnerGoal = 0;
        await H.SeedAsync(async db =>
        {
            var lSalary = await db.Categories.SingleAsync(c => c.Id == j.SalaryId);
            var pSalary = new Category { UserId = j.Partner, Name = "Salary", Kind = CategoryKind.Income };
            db.Transactions.AddRange(Income(j.Ledger, lSalary, 100_000), Income(j.Partner, pSalary, 50_000));
            var goal = new SavingsAccount { UserId = j.Partner, Name = "Partner pot", CurrentBalanceMinor = 30_000 };
            var ledgerGoal = new SavingsAccount { UserId = j.Ledger, Name = "House", CurrentBalanceMinor = 8_000 };
            db.SavingsContributions.AddRange(
                Leg(j.Partner, goal, 20_000, SavingsContributionSource.IncomeAllocation, ledger: j.Ledger),  // joint-era
                Leg(j.Partner, goal, 10_000, SavingsContributionSource.IncomeAllocation),                      // personal
                Leg(j.Partner, ledgerGoal, 8_000, SavingsContributionSource.IncomeAllocation, ledger: j.Ledger));
            await db.SaveChangesAsync();
            partnerGoal = goal.Id;
        });
        var before = await SnapshotAsync(j.Partner, j.Stranger);
        before.Checking[j.Partner].Should().Be(50_000 - 10_000);

        (await DeleteAsync(j.Ledger)).Succeeded.Should().BeTrue();

        ShouldMatch(await SnapshotAsync(j.Partner, j.Stranger), before);
        (await H.QueryAsync(db => db.SavingsContributions.CountAsync(c => c.SavingsAccountId == partnerGoal))).Should().Be(2);
    }

    [Fact]
    public async Task A_failed_identity_delete_rolls_back_the_unwind_and_the_refiling()
    {
        var j = await JointSeed.SeedActiveAsync(H, "adel-d");
        int legId = 0;
        await H.SeedAsync(async db =>
        {
            var goal = new SavingsAccount { UserId = j.Ledger, Name = "House", CurrentBalanceMinor = 15_000 };
            var leg = Leg(j.Partner, goal, 15_000, SavingsContributionSource.IncomeAllocation, ledger: j.Ledger);
            db.SavingsContributions.Add(leg);
            await db.SaveChangesAsync();
            legId = leg.Id;
        });

        using (var scope = H.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
            var partner = await users.FindByIdAsync(j.Partner);
            // Someone else changes the account after it was loaded, so Identity's delete fails its concurrency check.
            await H.SeedAsync(async db =>
            {
                (await db.Users.SingleAsync(u => u.Id == j.Partner)).ConcurrencyStamp = Guid.NewGuid().ToString();
                await db.SaveChangesAsync();
            });
            var result = await scope.ServiceProvider.GetRequiredService<AccountDeletionService>().DeleteAsync(partner!);
            result.Succeeded.Should().BeFalse();
        }

        (await H.QueryAsync(db => db.Users.AnyAsync(u => u.Id == j.Partner))).Should().BeTrue();
        (await H.QueryAsync(db => db.JointBudgets.AnyAsync(x => x.PartnerUserId == j.Partner))).Should().BeTrue();
        (await H.QueryAsync(db => db.SavingsContributions.SingleAsync(c => c.Id == legId))).UserId.Should().Be(j.Partner);
        (await H.QueryAsync(db => db.BudgetNotifications.AnyAsync())).Should().BeFalse();
    }
}
