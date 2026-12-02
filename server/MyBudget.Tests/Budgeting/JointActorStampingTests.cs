using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using MyBudget.Features.Budgeting.Domain;
using MyBudget.Features.Budgeting.Dtos;
using MyBudget.Features.Budgeting.Services;
using MyBudget.Features.Savings.Domain;
using MyBudget.Features.Sharing.Domain;
using MyBudget.Tests.Infrastructure;

namespace MyBudget.Tests.Budgeting;

/// <summary>Joint budget: recurring, reconcile and lock writes stamp the acting partner.</summary>
public sealed class JointActorStampingTests(SqliteInMemoryFixture fx) : IClassFixture<SqliteInMemoryFixture>
{
    private static readonly DateTimeOffset Now = new(2026, 6, 15, 12, 0, 0, TimeSpan.Zero);
    private static DateOnly Today => DateOnly.FromDateTime(Now.UtcDateTime);

    private RecurringTransactionService Recurring() =>
        new(fx, new FixedTimeProvider(Now), NullLogger<RecurringTransactionService>.Instance);

    private sealed record Pair(string L, string P, int SalaryId);

    private async Task<Pair> SeedPairAsync(bool joint = true)
    {
        var tag = Guid.NewGuid().ToString("N")[..10];
        var l = "L" + tag; var p = "P" + tag;
        await using var db = fx.NewContext();
        db.Users.AddRange(TestData.User(l), TestData.User(p));
        var salary = new Category { UserId = l, Name = "Salary", Kind = CategoryKind.Income };
        db.Categories.Add(salary);
        if (joint)
        {
            db.BudgetShares.Add(new BudgetShare { OwnerUserId = l, MemberUserId = p, Role = BudgetRole.Editor, GrantedAt = Now });
            db.JointBudgets.Add(new JointBudget
            {
                LedgerUserId = l, PartnerUserId = p, ProposedByUserId = l,
                Status = JointBudgetStatus.Active, CreatedAt = Now, AcceptedAt = Now,
            });
        }
        await db.SaveChangesAsync();
        return new Pair(l, p, salary.Id);
    }

    private static RecurringTransactionInput Input(int categoryId, int? savingsId = null, decimal? pct = null) =>
        new(categoryId, 1000m, RecurrenceFrequency.Monthly, Today, SavingsAccountId: savingsId,
            SavingsAllocationPercentage: pct);

    private async Task<int> SeedSavingsGoalAsync(string owner)
    {
        await using var db = fx.NewContext();
        var a = new SavingsAccount { UserId = owner, Name = "Pot", Currency = "CAD" };
        db.SavingsAccounts.Add(a);
        await db.SaveChangesAsync();
        return a.Id;
    }

    [Fact]
    public async Task Recurring_added_by_partner_stamps_creator_and_generated_rows()
    {
        var x = await SeedPairAsync();
        var svc = Recurring();

        var added = await svc.AddAsync(x.L, Input(x.SalaryId), actorUserId: x.P);
        added.CreatedByUserId.Should().Be(x.P);
        await svc.GenerateDueForUserAsync(x.L);

        await using var db = fx.NewContext();
        var tx = await db.Transactions.SingleAsync(t => t.UserId == x.L && t.CategoryId == x.SalaryId);
        tx.CreatedByUserId.Should().Be(x.P);
    }

    [Fact]
    public async Task Recurring_added_by_the_budget_owner_is_stamped_with_the_owner()
    {
        var x = await SeedPairAsync();
        var svc = Recurring();

        (await svc.AddAsync(x.L, Input(x.SalaryId), actorUserId: x.L)).CreatedByUserId.Should().Be(x.L);
        (await svc.AddAsync(x.L, Input(x.SalaryId))).CreatedByUserId.Should().Be(x.L);
    }

    [Fact]
    public async Task Generated_savings_goal_allocation_of_partner_item_lands_under_partner()
    {
        var x = await SeedPairAsync();
        var goal = await SeedSavingsGoalAsync(x.P);
        var svc = Recurring();

        await svc.AddAsync(x.L, Input(x.SalaryId, goal, 10m), actorUserId: x.P);
        await svc.GenerateDueForUserAsync(x.L);

        await using var db = fx.NewContext();
        var c = await db.SavingsContributions.SingleAsync(s => s.SavingsAccountId == goal);
        c.UserId.Should().Be(x.P);
        c.Source.Should().Be(SavingsContributionSource.Paycheck);
    }

    [Fact]
    public async Task Recurring_into_joint_budget_rejects_a_savings_goal_that_is_not_the_partners()
    {
        var x = await SeedPairAsync();
        var ledgerOnlyGoal = await SeedSavingsGoalAsync(x.L);   // the budget owner's goal is not the partner's
        var svc = Recurring();

        var act = () => svc.AddAsync(x.L, Input(x.SalaryId, ledgerOnlyGoal, 10m), actorUserId: x.P);
        await act.Should().ThrowAsync<RecurringTransactionException>();

        await using var db = fx.NewContext();
        (await db.RecurringTransactions.AnyAsync(r => r.UserId == x.L)).Should().BeFalse();
    }

    [Fact]
    public async Task Recurring_rejects_a_category_from_another_budget()
    {
        var x = await SeedPairAsync(joint: false);
        var y = await SeedPairAsync(joint: false);

        var act = () => Recurring().AddAsync(x.L, Input(y.SalaryId), actorUserId: x.L);
        await act.Should().ThrowAsync<RecurringTransactionException>();
    }

    [Fact]
    public async Task Owner_can_edit_the_amount_of_a_partner_item_that_pays_into_the_partners_goal()
    {
        var x = await SeedPairAsync();
        var goal = await SeedSavingsGoalAsync(x.P);
        var svc = Recurring();
        var item = await svc.AddAsync(x.L, Input(x.SalaryId, goal, 10m), actorUserId: x.P);

        var edited = Input(x.SalaryId, goal, 10m) with { Amount = 1500m };
        (await svc.UpdateAsync(x.L, item.Id, edited)).Should().BeTrue();
    }

    [Fact]
    public async Task Repointing_the_goal_validates_against_the_payer()
    {
        var x = await SeedPairAsync();
        var ownersGoal = await SeedSavingsGoalAsync(x.L);
        var partnersGoal = await SeedSavingsGoalAsync(x.P);
        var svc = Recurring();
        var item = await svc.AddAsync(x.L, Input(x.SalaryId, partnersGoal, 10m), actorUserId: x.P);

        // The owner edits, but the payer is the partner: the owner's own goal is not the payer's to credit.
        var act = () => svc.UpdateAsync(x.L, item.Id, Input(x.SalaryId, ownersGoal, 10m));
        await act.Should().ThrowAsync<RecurringTransactionException>();
    }

    [Fact]
    public async Task Reconcile_by_partner_stamps_creator()
    {
        var x = await SeedPairAsync();
        var txns = new TransactionService(fx, new FixedTimeProvider(Now), new BudgetingService(fx, new FixedTimeProvider(Now)));

        (await txns.ReconcileCheckingBalanceAsync(x.L, 5000, Today, actorUserId: x.P)).Should().BeTrue();

        await using var db = fx.NewContext();
        var row = await db.Transactions.SingleAsync(t => t.UserId == x.L && t.Description == TransactionService.ReconciliationDescription);
        row.CreatedByUserId.Should().Be(x.P);
    }

    [Fact]
    public async Task Lock_by_partner_records_the_partner_and_unlock_clears_it()
    {
        var x = await SeedPairAsync();
        var svc = new BudgetLockService(fx, new FixedTimeProvider(Now));

        await svc.LockNextMonthAsync(x.L, true, x.P);
        await using (var db = fx.NewContext())
            (await db.BudgetMonthLocks.SingleAsync(l => l.UserId == x.L)).LockedByUserId.Should().Be(x.P);

        await svc.LockNextMonthAsync(x.L, false, x.P);
        await using var db2 = fx.NewContext();
        (await db2.BudgetMonthLocks.SingleAsync(l => l.UserId == x.L)).LockedByUserId.Should().BeNull();
    }

    [Fact]
    public async Task Lock_by_the_budget_owner_leaves_the_locker_null()
    {
        var x = await SeedPairAsync();

        await new BudgetLockService(fx, new FixedTimeProvider(Now)).LockNextMonthAsync(x.L, true, x.L);

        await using var db = fx.NewContext();
        (await db.BudgetMonthLocks.SingleAsync(l => l.UserId == x.L)).LockedByUserId.Should().BeNull();
    }

    [Fact]
    public async Task Auto_lock_is_set_on_the_budget_owner_and_stamps_next_month()
    {
        var x = await SeedPairAsync();

        var status = await new BudgetLockService(fx, new FixedTimeProvider(Now)).SetAutoLockAsync(x.L, true);

        status.AutoLockEnabled.Should().BeTrue();
        status.Locked.Should().BeTrue();
        await using var db = fx.NewContext();
        (await db.Users.SingleAsync(u => u.Id == x.L)).AutoLockNextMonthBudget.Should().BeTrue();
        (await db.Users.SingleAsync(u => u.Id == x.P)).AutoLockNextMonthBudget.Should().BeFalse();
    }
}
