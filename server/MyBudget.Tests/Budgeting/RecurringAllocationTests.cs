using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using MyBudget.Data;
using MyBudget.Features.Budgeting.Domain;
using MyBudget.Features.Budgeting.Dtos;
using MyBudget.Features.Budgeting.Services;
using MyBudget.Features.Debts.Domain;
using MyBudget.Features.Savings.Domain;
using MyBudget.Tests.Infrastructure;

namespace MyBudget.Tests.Budgeting;

/// <summary>
/// Recurring income that diverts part of each occurrence into a savings goal or toward a debt, against real
/// SQLite. The goal/debt balance, its ledger row, the spendable remainder and the schedule advance all commit
/// in one SaveChanges, so a conflict can never double-post or post an income without its allocation.
/// </summary>
public class RecurringAllocationTests(SqliteInMemoryFixture fx) : IClassFixture<SqliteInMemoryFixture>
{
    private static readonly DateTimeOffset Now = new(2026, 3, 15, 12, 0, 0, TimeSpan.Zero);
    private static DateOnly Today => DateOnly.FromDateTime(Now.UtcDateTime);

    private RecurringTransactionService NewService() =>
        new(fx, new FixedTimeProvider(Now), NullLogger<RecurringTransactionService>.Instance);

    private async Task<(int Cat, int Goal, int Debt)> SeedAsync(string user, long goalMinor = 0, long debtMinor = 500_000)
    {
        await using var ctx = fx.NewContext();
        ctx.Users.Add(TestData.User(user));
        var cat = new Category { UserId = user, Name = "Salary", Kind = CategoryKind.Income };
        var goal = new SavingsAccount { UserId = user, Name = "Trip", CurrentBalanceMinor = goalMinor, CreatedAt = Now };
        var debt = new Debt
        {
            UserId = user, Name = "Loan", OriginalPrincipalMinor = debtMinor, CurrentBalanceMinor = debtMinor, CreatedAt = Now,
        };
        ctx.AddRange(cat, goal, debt);
        await ctx.SaveChangesAsync();
        if (goalMinor > 0)
        {
            ctx.SavingsContributions.Add(new SavingsContribution
            {
                UserId = user, SavingsAccountId = goal.Id, AmountMinor = goalMinor, Date = Today,
                Source = SavingsContributionSource.Manual, CreatedAt = Now,
            });
            await ctx.SaveChangesAsync();
        }
        return (cat.Id, goal.Id, debt.Id);
    }

    private static RecurringTransactionInput Input(
        int cat, decimal amount, DateOnly start, RecurrenceFrequency freq = RecurrenceFrequency.Monthly,
        int? goal = null, decimal? flat = null, decimal? pct = null, int? debt = null, decimal? debtFlat = null) =>
        new(cat, amount, freq, start, Description: "Paycheck",
            SavingsAccountId: goal, SavingsAllocationAmount: flat, SavingsAllocationPercentage: pct,
            DebtId: debt, DebtAllocationAmount: debtFlat);

    private async Task AssertGoalInvariantAsync(int goalId)
    {
        await using var ctx = fx.NewContext();
        var goal = await ctx.SavingsAccounts.SingleAsync(g => g.Id == goalId);
        var sum = await ctx.SavingsContributions.Where(c => c.SavingsAccountId == goalId).SumAsync(c => c.AmountMinor);
        goal.CurrentBalanceMinor.Should().Be(sum, "a goal's balance equals the sum of its contributions");
    }

    [Fact]
    public async Task Income_with_savings_allocation_posts_remainder_and_paycheck_contribution()
    {
        const string user = "ra-flat";
        var (cat, goal, _) = await SeedAsync(user);
        await NewService().AddAsync(user, Input(cat, 3000m, Today, goal: goal, flat: 500m));

        (await NewService().GenerateDueForUserAsync(user)).Should().Be(1);

        await using var ctx = fx.NewContext();
        var income = await ctx.Transactions.SingleAsync(t => t.UserId == user);
        income.AmountMinor.Should().Be(250_000, "3000 income - 500 to the goal");
        income.Date.Should().Be(Today);
        var contribution = await ctx.SavingsContributions.SingleAsync(c => c.SavingsAccountId == goal);
        contribution.AmountMinor.Should().Be(50_000);
        contribution.Source.Should().Be(SavingsContributionSource.Paycheck);
        contribution.Date.Should().Be(Today);
        contribution.Note.Should().Be("Auto allocation from Paycheck");
        (await ctx.SavingsAccounts.SingleAsync(g => g.Id == goal)).CurrentBalanceMinor.Should().Be(50_000);
    }

    [Fact]
    public async Task Fully_allocated_income_posts_no_zero_row_but_still_contributes()
    {
        const string user = "ra-full";
        var (cat, goal, _) = await SeedAsync(user);
        await NewService().AddAsync(user, Input(cat, 100m, Today, goal: goal, flat: 900m)); // clamps to 100

        await NewService().GenerateDueForUserAsync(user);

        await using var ctx = fx.NewContext();
        (await ctx.Transactions.AnyAsync(t => t.UserId == user)).Should().BeFalse();
        (await ctx.SavingsContributions.SingleAsync(c => c.SavingsAccountId == goal)).AmountMinor.Should().Be(10_000);
        (await ctx.RecurringTransactions.SingleAsync(r => r.UserId == user)).NextDueDate.Should().Be(Today.AddMonths(1));
    }

    [Fact]
    public async Task Percentage_allocation_posts_rounded_share()
    {
        const string user = "ra-pct";
        var (cat, goal, _) = await SeedAsync(user);
        await NewService().AddAsync(user, Input(cat, 333.33m, Today, goal: goal, pct: 10m)); // 33333 * 10% = 3333.3 -> 3333

        await NewService().GenerateDueForUserAsync(user);

        await using var ctx = fx.NewContext();
        (await ctx.SavingsContributions.SingleAsync(c => c.SavingsAccountId == goal)).AmountMinor.Should().Be(3_333);
        (await ctx.Transactions.SingleAsync(t => t.UserId == user)).AmountMinor.Should().Be(33_333 - 3_333);
        await AssertGoalInvariantAsync(goal);
    }

    [Fact]
    public async Task Flat_amount_wins_over_percentage_and_percentage_is_cleared()
    {
        const string user = "ra-both";
        var (cat, goal, _) = await SeedAsync(user);
        var row = await NewService().AddAsync(user, Input(cat, 1000m, Today.AddDays(30), goal: goal, flat: 40m, pct: 50m));

        row.SavingsAllocationAmountMinor.Should().Be(4_000);
        row.SavingsAllocationPercentage.Should().BeNull();
    }

    [Fact]
    public async Task Debt_allocation_is_clamped_to_balance_and_stops_when_paid_off()
    {
        const string user = "ra-debt";
        var (cat, _, debt) = await SeedAsync(user, debtMinor: 20_000); // $200 owed
        await NewService().AddAsync(user, Input(cat, 3000m, Today.AddDays(-14), RecurrenceFrequency.BiWeekly, debt: debt, debtFlat: 150m));

        (await NewService().GenerateDueForUserAsync(user)).Should().Be(2); // two occurrences: 150 then the remaining 50

        await using var ctx = fx.NewContext();
        var payments = await ctx.DebtPayments.Where(p => p.DebtId == debt).OrderBy(p => p.Date).ToListAsync();
        payments.Select(p => p.AmountMinor).Should().Equal(15_000, 5_000);
        payments.Should().OnlyContain(p => p.Source == DebtPaymentSource.Paycheck);
        payments[0].Note.Should().Be("Auto payoff from Paycheck");
        (await ctx.Debts.SingleAsync(d => d.Id == debt)).CurrentBalanceMinor.Should().Be(0);
        (await ctx.Transactions.Where(t => t.UserId == user).OrderBy(t => t.Date).Select(t => t.AmountMinor).ToListAsync())
            .Should().Equal(285_000, 295_000);

        // Next occurrence: the debt is cleared, so nothing more is diverted and the full amount posts.
        await using (var c2 = fx.NewContext())
        {
            var item = await c2.RecurringTransactions.SingleAsync(r => r.UserId == user);
            item.NextDueDate = Today;
            await c2.SaveChangesAsync();
        }
        await NewService().GenerateDueForUserAsync(user);
        await using var c3 = fx.NewContext();
        (await c3.DebtPayments.CountAsync(p => p.DebtId == debt)).Should().Be(2);
        (await c3.Transactions.Where(t => t.UserId == user).OrderByDescending(t => t.Date).Select(t => t.AmountMinor).FirstAsync())
            .Should().Be(300_000);
    }

    [Fact]
    public async Task Goal_balance_equals_contribution_sum_after_generation()
    {
        const string user = "ra-sum";
        var (cat, goal, _) = await SeedAsync(user, goalMinor: 12_345);
        await NewService().AddAsync(user, Input(cat, 1000m, Today.AddDays(-21), RecurrenceFrequency.Weekly, goal: goal, pct: 12.5m));

        (await NewService().GenerateDueForUserAsync(user)).Should().Be(4);

        await AssertGoalInvariantAsync(goal);
        await using var ctx = fx.NewContext();
        (await ctx.SavingsAccounts.SingleAsync(g => g.Id == goal)).CurrentBalanceMinor.Should().Be(12_345 + 4 * 12_500);
    }

    [Fact]
    public async Task Allocation_generation_is_idempotent()
    {
        const string user = "ra-idem";
        var (cat, goal, debt) = await SeedAsync(user);
        await NewService().AddAsync(user, Input(cat, 3000m, Today, goal: goal, flat: 100m, debt: debt, debtFlat: 200m));

        (await NewService().GenerateDueForUserAsync(user)).Should().Be(1);
        (await NewService().GenerateDueForUserAsync(user)).Should().Be(0);

        await using var ctx = fx.NewContext();
        (await ctx.SavingsContributions.CountAsync(c => c.SavingsAccountId == goal)).Should().Be(1);
        (await ctx.DebtPayments.CountAsync(p => p.DebtId == debt)).Should().Be(1);
        (await ctx.Transactions.SingleAsync(t => t.UserId == user)).AmountMinor.Should().Be(270_000);
    }

    // Deterministic overlap, slice 2's interceptor pattern: just before the racing pass saves, a rival pass
    // generates and commits the same occurrence. The racing pass conflicts on NextDueDate (and the balances),
    // retries, finds nothing due, and the occurrence's rows exist exactly once.
    [Fact]
    public async Task Allocation_generation_is_overlap_safe()
    {
        const string user = "ra-overlap";
        var (cat, goal, debt) = await SeedAsync(user);
        var plain = NewService();
        await plain.AddAsync(user, Input(cat, 3000m, Today, goal: goal, flat: 100m, debt: debt, debtFlat: 200m));
        var rival = new RunRivalBeforeSave(() => plain.TryGenerateDueForUserAsync(user));
        var racing = new RecurringTransactionService(new InterceptingFactory(fx, rival), new FixedTimeProvider(Now),
            NullLogger<RecurringTransactionService>.Instance);

        var created = await racing.GenerateDueForUserAsync(user);

        rival.Ran.Should().BeTrue();
        rival.Result.Should().Be(1);
        created.Should().Be(0, "the racing pass lost, and its retry found nothing due");
        await using var ctx = fx.NewContext();
        (await ctx.SavingsContributions.CountAsync(c => c.SavingsAccountId == goal)).Should().Be(1);
        (await ctx.DebtPayments.CountAsync(p => p.DebtId == debt)).Should().Be(1);
        (await ctx.Transactions.CountAsync(t => t.UserId == user)).Should().Be(1);
        (await ctx.SavingsAccounts.SingleAsync(g => g.Id == goal)).CurrentBalanceMinor.Should().Be(10_000);
        (await ctx.Debts.SingleAsync(d => d.Id == debt)).CurrentBalanceMinor.Should().Be(480_000);
        await AssertGoalInvariantAsync(goal);
    }

    // A rival moves only the goal's balance (a manual contribution), leaving the schedule alone. The generation
    // save then conflicts on the goal's balance token alone, writing nothing, and the retry posts once on top of
    // the rival's balance: the transaction is never posted without its contribution, nor twice.
    [Fact]
    public async Task A_goal_balance_conflict_retries_and_posts_the_allocation_once()
    {
        const string user = "ra-balrace";
        var (cat, goal, _) = await SeedAsync(user, goalMinor: 1_000);
        await NewService().AddAsync(user, Input(cat, 3000m, Today, goal: goal, flat: 100m));
        var rival = new BumpGoalBeforeFirstSave(fx, goal);
        var racing = new RecurringTransactionService(new InterceptingFactory(fx, rival), new FixedTimeProvider(Now),
            NullLogger<RecurringTransactionService>.Instance);

        (await racing.GenerateDueForUserAsync(user)).Should().Be(1);

        rival.Ran.Should().BeTrue();
        await using var ctx = fx.NewContext();
        (await ctx.SavingsContributions.CountAsync(c => c.SavingsAccountId == goal && c.Source == SavingsContributionSource.Paycheck))
            .Should().Be(1);
        (await ctx.Transactions.CountAsync(t => t.UserId == user)).Should().Be(1);
        (await ctx.SavingsAccounts.SingleAsync(g => g.Id == goal)).CurrentBalanceMinor.Should().Be(1_000 + 700 + 10_000);
        await AssertGoalInvariantAsync(goal);
    }

    [Fact]
    public async Task A_balance_conflict_that_survives_the_retry_writes_nothing()
    {
        const string user = "ra-balrace2";
        var (cat, goal, _) = await SeedAsync(user);
        await NewService().AddAsync(user, Input(cat, 3000m, Today, goal: goal, flat: 100m));
        var racing = new RecurringTransactionService(new InterceptingFactory(fx, new BumpGoalBeforeFirstSave(fx, goal, always: true)),
            new FixedTimeProvider(Now), NullLogger<RecurringTransactionService>.Instance);

        var act = async () => await racing.GenerateDueForUserAsync(user);

        await act.Should().ThrowAsync<DbUpdateConcurrencyException>();
        await using var ctx = fx.NewContext();
        (await ctx.Transactions.AnyAsync(t => t.UserId == user)).Should().BeFalse("no income without its allocation");
        (await ctx.SavingsContributions.AnyAsync(c => c.SavingsAccountId == goal && c.Source == SavingsContributionSource.Paycheck))
            .Should().BeFalse();
        (await ctx.RecurringTransactions.SingleAsync(r => r.UserId == user)).NextDueDate.Should().Be(Today);
    }

    [Fact]
    public async Task Deleting_goal_after_allocation_keeps_generation_working()
    {
        const string user = "ra-delete";
        var (cat, goal, debt) = await SeedAsync(user);
        await NewService().AddAsync(user, Input(cat, 1000m, Today.AddDays(-7), RecurrenceFrequency.Weekly,
            goal: goal, flat: 100m, debt: debt, debtFlat: 50m));
        await NewService().GenerateDueForUserAsync(user); // two occurrences

        await using (var ctx = fx.NewContext())
        {
            ctx.SavingsAccounts.Remove(await ctx.SavingsAccounts.SingleAsync(g => g.Id == goal));
            ctx.Debts.Remove(await ctx.Debts.SingleAsync(d => d.Id == debt));
            await ctx.SaveChangesAsync();
        }
        await using (var ctx = fx.NewContext())
        {
            var item = await ctx.RecurringTransactions.SingleAsync(r => r.UserId == user);
            item.SavingsAccountId.Should().BeNull();
            item.DebtId.Should().BeNull();
            item.NextDueDate = Today;
            await ctx.SaveChangesAsync();
        }

        (await NewService().GenerateDueForUserAsync(user)).Should().Be(1);

        await using var check = fx.NewContext();
        (await check.Transactions.Where(t => t.UserId == user).OrderByDescending(t => t.Date).Select(t => t.AmountMinor).FirstAsync())
            .Should().Be(100_000, "with no goal or debt left, the whole amount posts");
    }

    [Fact]
    public async Task Archived_goal_or_debt_at_generation_time_gets_no_allocation_and_full_amount_posts()
    {
        const string user = "ra-archived";
        var (cat, goal, debt) = await SeedAsync(user);
        await NewService().AddAsync(user, Input(cat, 1000m, Today, goal: goal, flat: 100m, debt: debt, debtFlat: 50m));
        await using (var ctx = fx.NewContext())
        {
            (await ctx.SavingsAccounts.SingleAsync(g => g.Id == goal)).IsArchived = true;
            (await ctx.Debts.SingleAsync(d => d.Id == debt)).IsArchived = true;
            await ctx.SaveChangesAsync();
        }

        (await NewService().GenerateDueForUserAsync(user)).Should().Be(1);

        await using var check = fx.NewContext();
        (await check.Transactions.SingleAsync(t => t.UserId == user)).AmountMinor.Should().Be(100_000);
        (await check.SavingsContributions.AnyAsync(c => c.SavingsAccountId == goal)).Should().BeFalse();
        (await check.DebtPayments.AnyAsync(p => p.DebtId == debt)).Should().BeFalse();
        (await check.SavingsAccounts.SingleAsync(g => g.Id == goal)).CurrentBalanceMinor.Should().Be(0);
        (await check.Debts.SingleAsync(d => d.Id == debt)).CurrentBalanceMinor.Should().Be(500_000);
    }

    [Fact]
    public async Task Foreign_goal_or_debt_is_rejected_and_saves_nothing()
    {
        var (cat, _, _) = await SeedAsync("ra-own");
        var (_, otherGoal, otherDebt) = await SeedAsync("ra-other");

        var goalAct = async () => await NewService().AddAsync("ra-own", Input(cat, 10m, Today, goal: otherGoal, flat: 1m));
        var debtAct = async () => await NewService().AddAsync("ra-own", Input(cat, 10m, Today, debt: otherDebt, debtFlat: 1m));

        (await goalAct.Should().ThrowAsync<RecurringTransactionException>()).WithMessage("That savings goal isn't available.");
        (await debtAct.Should().ThrowAsync<RecurringTransactionException>()).WithMessage("That debt isn't available.");
        await using var ctx = fx.NewContext();
        (await ctx.RecurringTransactions.AnyAsync(r => r.UserId == "ra-own")).Should().BeFalse();
    }

    [Fact]
    public async Task Archived_goal_or_debt_is_rejected_on_create_but_an_unchanged_one_stays_editable()
    {
        const string user = "ra-arch-val";
        var (cat, goal, debt) = await SeedAsync(user);
        var item = await NewService().AddAsync(user, Input(cat, 10m, Today.AddDays(30), goal: goal, flat: 1m, debt: debt, debtFlat: 1m));
        await using (var ctx = fx.NewContext())
        {
            (await ctx.SavingsAccounts.SingleAsync(g => g.Id == goal)).IsArchived = true;
            (await ctx.Debts.SingleAsync(d => d.Id == debt)).IsArchived = true;
            await ctx.SaveChangesAsync();
        }

        var create = async () => await NewService().AddAsync(user, Input(cat, 10m, Today, goal: goal, flat: 1m));
        var createDebt = async () => await NewService().AddAsync(user, Input(cat, 10m, Today, debt: debt, debtFlat: 1m));
        await create.Should().ThrowAsync<RecurringTransactionException>().WithMessage("That savings goal isn't available.");
        await createDebt.Should().ThrowAsync<RecurringTransactionException>().WithMessage("That debt isn't available.");

        // Re-saving the same target (an unrelated edit) is not blocked by the target having since been archived.
        (await NewService().UpdateAsync(user, item.Id, Input(cat, 99m, Today.AddDays(30), goal: goal, flat: 1m, debt: debt, debtFlat: 1m)))
            .Should().BeTrue();
    }

    [Fact]
    public async Task Update_can_clear_allocations()
    {
        const string user = "ra-clear";
        var (cat, goal, debt) = await SeedAsync(user);
        var item = await NewService().AddAsync(user, Input(cat, 10m, Today.AddDays(30), goal: goal, pct: 5m, debt: debt, debtFlat: 3m));

        await NewService().UpdateAsync(user, item.Id, Input(cat, 10m, Today.AddDays(30)));

        await using var ctx = fx.NewContext();
        var row = await ctx.RecurringTransactions.SingleAsync(r => r.Id == item.Id);
        row.SavingsAccountId.Should().BeNull();
        row.SavingsAllocationPercentage.Should().BeNull();
        row.DebtId.Should().BeNull();
        row.DebtAllocationAmountMinor.Should().BeNull();
    }

    [Fact]
    public async Task Options_list_only_the_callers_active_goals_and_unpaid_debts()
    {
        const string user = "ra-opts";
        var (_, goal, debt) = await SeedAsync(user);
        await SeedAsync("ra-opts-other");
        await using (var ctx = fx.NewContext())
        {
            ctx.SavingsAccounts.Add(new SavingsAccount { UserId = user, Name = "Old", IsArchived = true, CreatedAt = Now });
            ctx.Debts.AddRange(
                new Debt { UserId = user, Name = "Done", OriginalPrincipalMinor = 100, CurrentBalanceMinor = 0, CreatedAt = Now },
                new Debt { UserId = user, Name = "Old", OriginalPrincipalMinor = 100, CurrentBalanceMinor = 100, IsArchived = true, CreatedAt = Now });
            await ctx.SaveChangesAsync();
        }

        var (goals, debts) = await NewService().GetAllocationOptionsAsync(user);

        goals.Should().ContainSingle().Which.Should().Be(new AllocationGoalOption(goal, "Trip"));
        debts.Should().ContainSingle().Which.Should().Be(new AllocationDebtOption(debt, "Loan", 500_000));
    }

    [Fact]
    public async Task Expense_item_with_a_goal_or_debt_is_rejected()
    {
        const string user = "ra-expense";
        var (_, goal, debt) = await SeedAsync(user);
        int expense;
        await using (var ctx = fx.NewContext())
        {
            var c = new Category { UserId = user, Name = "Rent", Kind = CategoryKind.Expense };
            ctx.Categories.Add(c);
            await ctx.SaveChangesAsync();
            expense = c.Id;
        }

        var g = async () => await NewService().AddAsync(user, Input(expense, 10m, Today, goal: goal, flat: 1m));
        var d = async () => await NewService().AddAsync(user, Input(expense, 10m, Today, debt: debt, debtFlat: 1m));

        await g.Should().ThrowAsync<RecurringTransactionException>().WithMessage("Only income can be split to a savings goal or debt.");
        await d.Should().ThrowAsync<RecurringTransactionException>().WithMessage("Only income can be split to a savings goal or debt.");
        var plain = await NewService().AddAsync(user, Input(expense, 10m, Today.AddDays(30)));
        var edit = async () => await NewService().UpdateAsync(user, plain.Id, Input(expense, 10m, Today.AddDays(30), goal: goal, flat: 1m));
        await edit.Should().ThrowAsync<RecurringTransactionException>().WithMessage("Only income can be split to a savings goal or debt.");
    }

    [Fact]
    public async Task Generation_ignores_allocation_fields_on_a_non_income_row()
    {
        const string user = "ra-expense-gen";
        var (_, goal, debt) = await SeedAsync(user);
        await using (var ctx = fx.NewContext())
        {
            var c = new Category { UserId = user, Name = "Rent", Kind = CategoryKind.Expense };
            ctx.Categories.Add(c);
            await ctx.SaveChangesAsync();
            ctx.RecurringTransactions.Add(new RecurringTransaction
            {
                UserId = user, CategoryId = c.Id, AmountMinor = 100_000, Currency = "CAD",
                Frequency = RecurrenceFrequency.Monthly, StartDate = Today, NextDueDate = Today, IsActive = true,
                SavingsAccountId = goal, SavingsAllocationAmountMinor = 10_000, DebtId = debt, DebtAllocationAmountMinor = 5_000,
                CreatedAt = Now,
            });
            await ctx.SaveChangesAsync();
        }

        (await NewService().GenerateDueForUserAsync(user)).Should().Be(1);

        await using var check = fx.NewContext();
        (await check.Transactions.SingleAsync(t => t.UserId == user)).AmountMinor.Should().Be(100_000);
        (await check.SavingsContributions.AnyAsync(c => c.SavingsAccountId == goal)).Should().BeFalse();
        (await check.DebtPayments.AnyAsync(p => p.DebtId == debt)).Should().BeFalse();
        (await check.Debts.SingleAsync(x => x.Id == debt)).CurrentBalanceMinor.Should().Be(500_000);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(101)]
    public async Task Percentage_outside_0_to_100_is_rejected(double pct)
    {
        var user = $"ra-pctbad{pct}";
        var (cat, goal, _) = await SeedAsync(user);

        var act = async () => await NewService().AddAsync(user, Input(cat, 10m, Today, goal: goal, pct: (decimal)pct));

        await act.Should().ThrowAsync<RecurringTransactionException>();
        await using var ctx = fx.NewContext();
        (await ctx.RecurringTransactions.AnyAsync(r => r.UserId == user)).Should().BeFalse();
    }

    [Fact]
    public async Task Negative_flat_amounts_are_rejected()
    {
        const string user = "ra-negflat";
        var (cat, goal, debt) = await SeedAsync(user);

        var g = async () => await NewService().AddAsync(user, Input(cat, 10m, Today, goal: goal, flat: -1m));
        var d = async () => await NewService().AddAsync(user, Input(cat, 10m, Today, debt: debt, debtFlat: -1m));

        await g.Should().ThrowAsync<RecurringTransactionException>();
        await d.Should().ThrowAsync<RecurringTransactionException>();
    }

    [Fact]
    public async Task Zero_percent_allocation_posts_the_full_amount_and_no_contribution()
    {
        const string user = "ra-zero";
        var (cat, goal, _) = await SeedAsync(user);
        await NewService().AddAsync(user, Input(cat, 100m, Today, goal: goal, pct: 0m));

        await NewService().GenerateDueForUserAsync(user);

        await using var ctx = fx.NewContext();
        (await ctx.Transactions.SingleAsync(t => t.UserId == user)).AmountMinor.Should().Be(10_000);
        (await ctx.SavingsContributions.AnyAsync(c => c.SavingsAccountId == goal)).Should().BeFalse();
        await AssertGoalInvariantAsync(goal);
    }

    // Pins the source: 100% (or a flat amount above the income) clamps to the income, so the whole occurrence
    // is a contribution and no zero-value ledger row is posted.
    [Theory]
    [InlineData(100, null)]
    [InlineData(null, 250)]
    public async Task Full_or_oversized_allocation_clamps_to_income_and_posts_no_remainder(int? pct, int? flat)
    {
        var user = $"ra-clampfull{pct}{flat}";
        var (cat, goal, _) = await SeedAsync(user);
        await NewService().AddAsync(user, Input(cat, 100m, Today, goal: goal, pct: pct, flat: flat));

        await NewService().GenerateDueForUserAsync(user);

        await using var ctx = fx.NewContext();
        (await ctx.Transactions.AnyAsync(t => t.UserId == user)).Should().BeFalse();
        (await ctx.SavingsContributions.SingleAsync(c => c.SavingsAccountId == goal)).AmountMinor.Should().Be(10_000);
        await AssertGoalInvariantAsync(goal);
    }

    [Fact]
    public async Task Allocation_leaves_budget_month_income_equal_to_the_remainder_and_spent_unchanged()
    {
        const string user = "ra-month";
        var (cat, goal, debt) = await SeedAsync(user);
        await NewService().AddAsync(user, Input(cat, 3000m, Today, goal: goal, flat: 500m, debt: debt, debtFlat: 200m));
        await NewService().GenerateDueForUserAsync(user);

        var month = await new BudgetMonthService(fx).GetMonthAsync(user, Today.Year, Today.Month);

        month.IncomeMinor.Should().Be(230_000, "3000 - 500 to the goal - 200 to the debt");
        month.Groups.SelectMany(g => g.Categories).Sum(c => c.SpentMinor).Should().Be(0);
    }

    private sealed class RunRivalBeforeSave(Func<Task<int>> rival) : SaveChangesInterceptor
    {
        public bool Ran { get; private set; }
        public int Result { get; private set; }

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken ct = default)
        {
            if (!Ran)
            {
                Ran = true;
                Result = await rival();
            }
            return result;
        }
    }

    private sealed class BumpGoalBeforeFirstSave(SqliteInMemoryFixture fx, int goalId, bool always = false) : SaveChangesInterceptor
    {
        public bool Ran { get; private set; }

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken ct = default)
        {
            if (Ran && !always)
                return result;
            Ran = true;
            await using var rival = fx.NewContext();
            var row = await rival.SavingsAccounts.SingleAsync(g => g.Id == goalId, ct);
            rival.SavingsContributions.Add(new SavingsContribution
            {
                UserId = row.UserId, SavingsAccountId = goalId, AmountMinor = 700, Date = Today,
                Source = SavingsContributionSource.Manual, CreatedAt = Now,
            });
            row.CurrentBalanceMinor += 700;
            await rival.SaveChangesAsync(ct);
            return result;
        }
    }

    private sealed class InterceptingFactory(SqliteInMemoryFixture inner, IInterceptor interceptor) : IDbContextFactory<AppDbContext>
    {
        public AppDbContext CreateDbContext() => inner.CreateDbContext(interceptor);
    }
}
