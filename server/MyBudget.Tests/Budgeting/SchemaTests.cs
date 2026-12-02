using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MyBudget.Data;
using MyBudget.Features.Budgeting.Domain;
using MyBudget.Features.BugReports.Domain;
using MyBudget.Features.Debts.Domain;
using MyBudget.Features.Savings.Domain;
using MyBudget.Features.Sharing.Domain;
using MyBudget.Features.Vault.Domain;
using MyBudget.Tests.Infrastructure;

namespace MyBudget.Tests.Budgeting;

[Collection(ApiHostCollection.Name)]
public class SchemaTests
{

    [Fact]
    public async Task Deleting_user_cascades_budget_data()
    {
        using var host = new ApiTestHost(createSchema: true);
        using var scope = host.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        var user = new AppUser { UserName = "owner@example.test", Email = "owner@example.test" };
        Assert.True((await users.CreateAsync(user)).Succeeded);

        await host.SeedAsync(db =>
        {
            var category = new Category { UserId = user.Id, Name = "Groceries" };
            db.Categories.Add(category);
            db.Budgets.Add(new Budget { UserId = user.Id, Category = category, Year = 2026, Month = 5, LimitMinor = 50000 });
            db.Transactions.Add(new Transaction { UserId = user.Id, Category = category, AmountMinor = 1250, Date = new DateOnly(2026, 5, 3), CreatedByUserId = user.Id });
            db.CarryOverPlans.Add(new CarryOverPlan
            {
                UserId = user.Id, Category = category, Mode = CarryOverMode.Pick, StartYear = 2026, StartMonth = 1,
                Months = [new CarryOverPlanMonth { Year = 2026, Month = 2, Treatment = CarryMonthTreatment.Ignore }],
            });
            db.RecurringTransactions.Add(new RecurringTransaction { UserId = user.Id, Category = category, AmountMinor = 500, Frequency = RecurrenceFrequency.Weekly, StartDate = new DateOnly(2026, 5, 1), NextDueDate = new DateOnly(2026, 5, 1), CreatedByUserId = user.Id });
            db.BudgetMonthLocks.Add(new BudgetMonthLock { UserId = user.Id, Year = 2026, Month = 6, LockedAt = DateTimeOffset.UtcNow, LockedByUserId = user.Id });
            return Task.CompletedTask;
        });

        var result = await users.DeleteAsync(user);
        Assert.True(result.Succeeded, string.Join("; ", result.Errors.Select(e => e.Description)));

        await using var check = await host.Services.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync();
        Assert.Equal(0, await check.Categories.CountAsync(x => x.UserId == user.Id));
        Assert.Equal(0, await check.Budgets.CountAsync(x => x.UserId == user.Id));
        Assert.Equal(0, await check.Transactions.CountAsync(x => x.UserId == user.Id));
        Assert.Equal(0, await check.CarryOverPlans.CountAsync(x => x.UserId == user.Id));
        Assert.Equal(0, await check.CarryOverPlanMonths.CountAsync());
        Assert.Equal(0, await check.BudgetMonthLocks.CountAsync(x => x.UserId == user.Id));
        Assert.Equal(0, await check.RecurringTransactions.CountAsync(x => x.UserId == user.Id));
    }

    [Fact]
    public async Task Deleting_user_cascades_vault_and_bug_reports()
    {
        using var host = new ApiTestHost(createSchema: true);
        using var scope = host.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        var user = new AppUser { UserName = "vaulter@example.test", Email = "vaulter@example.test" };
        Assert.True((await users.CreateAsync(user)).Succeeded);

        await host.SeedAsync(db =>
        {
            db.UtilityAccounts.Add(new UtilityAccount { UserId = user.Id, Provider = "Power Co", Label = "Home", AccountNumber = "A-1", EncKeyId = "vault.v1" });
            db.BugReports.Add(new BugReport { UserId = user.Id, Title = "Broken", Description = "It broke", CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow });
            return Task.CompletedTask;
        });

        var result = await users.DeleteAsync(user);
        Assert.True(result.Succeeded, string.Join("; ", result.Errors.Select(e => e.Description)));

        await using var check = await host.Services.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync();
        Assert.Equal(0, await check.UtilityAccounts.CountAsync(x => x.UserId == user.Id));
        Assert.Equal(0, await check.BugReports.CountAsync(x => x.UserId == user.Id));
    }

    [Fact]
    public async Task Deleting_user_cascades_goal_and_debt_family_member_rows()
    {
        using var db = new SqliteInMemoryFixture();
        await using (var ctx = db.NewContext())
        {
            ctx.Users.AddRange(new AppUser { Id = "owner", UserName = "owner" }, new AppUser { Id = "member", UserName = "member" });
            ctx.SavingsAccounts.Add(new SavingsAccount
            {
                UserId = "owner", Name = "Trip",
                Members = [new SavingsAccountMember { UserId = "member", GrantedAt = DateTimeOffset.UtcNow }],
            });
            ctx.Debts.Add(new Debt
            {
                UserId = "owner", Name = "Card", OriginalPrincipalMinor = 100, CurrentBalanceMinor = 100,
                Members = [new DebtMember { UserId = "member", GrantedAt = DateTimeOffset.UtcNow }],
            });
            await ctx.SaveChangesAsync();
        }
        await using (var del = db.NewContext())
            await del.Users.Where(u => u.Id == "owner").ExecuteDeleteAsync();

        await using var read = db.NewContext();
        Assert.Equal(0, await read.SavingsAccountMembers.CountAsync());
        Assert.Equal(0, await read.DebtMembers.CountAsync());
    }

    [Fact]
    public async Task Deleting_user_cascades_goals_contributions_debts_payments()
    {
        using var host = new ApiTestHost(createSchema: true);
        using var scope = host.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        var user = new AppUser { UserName = "saver@example.test", Email = "saver@example.test" };
        Assert.True((await users.CreateAsync(user)).Succeeded);

        await host.SeedAsync(db =>
        {
            db.SavingsAccounts.Add(new SavingsAccount
            {
                UserId = user.Id, Name = "Rainy day", CurrentBalanceMinor = 1000,
                Contributions = [new SavingsContribution { UserId = user.Id, AmountMinor = 1000, Date = new DateOnly(2026, 5, 1), Source = SavingsContributionSource.Manual }],
            });
            db.Debts.Add(new Debt
            {
                UserId = user.Id, Name = "Card", OriginalPrincipalMinor = 5000, CurrentBalanceMinor = 4000,
                Payments = [new DebtPayment { UserId = user.Id, AmountMinor = 1000, Date = new DateOnly(2026, 5, 1), Source = DebtPaymentSource.Manual }],
            });
            return Task.CompletedTask;
        });

        var result = await users.DeleteAsync(user);
        Assert.True(result.Succeeded, string.Join("; ", result.Errors.Select(e => e.Description)));

        await using var check = await host.Services.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync();
        Assert.Equal(0, await check.SavingsAccounts.CountAsync());
        Assert.Equal(0, await check.SavingsContributions.CountAsync());
        Assert.Equal(0, await check.Debts.CountAsync());
        Assert.Equal(0, await check.DebtPayments.CountAsync());
    }

    [Fact]
    public async Task Deleting_goal_nulls_recurring_allocation()
    {
        using var db = new SqliteInMemoryFixture();
        int recurringId, goalId;
        await using (var ctx = db.NewContext())
        {
            ctx.Users.Add(new AppUser { Id = "u1", UserName = "u1" });
            var category = new Category { UserId = "u1", Name = "Salary", Kind = CategoryKind.Income };
            var goal = new SavingsAccount { UserId = "u1", Name = "Trip" };
            var item = new RecurringTransaction
            {
                UserId = "u1", Category = category, AmountMinor = 100_000, Frequency = RecurrenceFrequency.Monthly,
                StartDate = new DateOnly(2026, 1, 1), NextDueDate = new DateOnly(2026, 2, 1),
                SavingsAccount = goal, SavingsAllocationAmountMinor = 10_000,
            };
            ctx.RecurringTransactions.Add(item);
            await ctx.SaveChangesAsync();
            recurringId = item.Id;
            goalId = goal.Id;
        }
        // Fresh context that never loaded the recurring item: only the database FK can null it.
        await using (var del = db.NewContext())
            await del.SavingsAccounts.Where(g => g.Id == goalId).ExecuteDeleteAsync();

        await using var read = db.NewContext();
        var after = await read.RecurringTransactions.SingleAsync(r => r.Id == recurringId);
        Assert.Null(after.SavingsAccountId);
    }

    [Fact]
    public async Task Deleting_debt_nulls_recurring_allocation()
    {
        using var db = new SqliteInMemoryFixture();
        int recurringId, debtId;
        await using (var ctx = db.NewContext())
        {
            ctx.Users.Add(new AppUser { Id = "u1", UserName = "u1" });
            var category = new Category { UserId = "u1", Name = "Salary", Kind = CategoryKind.Income };
            var debt = new Debt { UserId = "u1", Name = "Card", OriginalPrincipalMinor = 9000, CurrentBalanceMinor = 9000 };
            var item = new RecurringTransaction
            {
                UserId = "u1", Category = category, AmountMinor = 100_000, Frequency = RecurrenceFrequency.Monthly,
                StartDate = new DateOnly(2026, 1, 1), NextDueDate = new DateOnly(2026, 2, 1),
                Debt = debt, DebtAllocationAmountMinor = 5_000,
            };
            ctx.RecurringTransactions.Add(item);
            await ctx.SaveChangesAsync();
            recurringId = item.Id;
            debtId = debt.Id;
        }
        await using (var del = db.NewContext())
            await del.Debts.Where(d => d.Id == debtId).ExecuteDeleteAsync();

        await using var read = db.NewContext();
        var after = await read.RecurringTransactions.SingleAsync(r => r.Id == recurringId);
        Assert.Null(after.DebtId);
    }

    [Fact]
    public async Task Goal_and_debt_balance_are_concurrency_tokens()
    {
        using var db = new SqliteInMemoryFixture();
        int goalId, debtId;
        await using (var ctx = db.NewContext())
        {
            ctx.Users.Add(new AppUser { Id = "u1", UserName = "u1" });
            var goal = new SavingsAccount { UserId = "u1", Name = "Trip", CurrentBalanceMinor = 100 };
            var debt = new Debt { UserId = "u1", Name = "Card", OriginalPrincipalMinor = 900, CurrentBalanceMinor = 900 };
            ctx.SavingsAccounts.Add(goal);
            ctx.Debts.Add(debt);
            await ctx.SaveChangesAsync();
            goalId = goal.Id;
            debtId = debt.Id;
        }

        await using var a = db.NewContext();
        await using var b = db.NewContext();
        var goalA = await a.SavingsAccounts.SingleAsync(g => g.Id == goalId);
        var goalB = await b.SavingsAccounts.SingleAsync(g => g.Id == goalId);
        goalA.CurrentBalanceMinor += 50;
        goalB.CurrentBalanceMinor += 70;
        await a.SaveChangesAsync();
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => b.SaveChangesAsync());

        // Separate contexts so this assertion can only fail because of the debt's token.
        await using var c = db.NewContext();
        await using var d = db.NewContext();
        var debtC = await c.Debts.SingleAsync(x => x.Id == debtId);
        var debtD = await d.Debts.SingleAsync(x => x.Id == debtId);
        debtC.CurrentBalanceMinor -= 100;
        debtD.CurrentBalanceMinor -= 200;
        await c.SaveChangesAsync();
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => d.SaveChangesAsync());
    }

    [Fact]
    public async Task Amounts_round_trip_as_minor_units()
    {
        using var db = new SqliteInMemoryFixture();
        await using (var ctx = db.NewContext())
        {
            ctx.Users.Add(new AppUser { Id = "u1", UserName = "u1" });
            ctx.Categories.Add(new Category { Id = 1, UserId = "u1", Name = "Salary", Kind = CategoryKind.Income });
            ctx.Transactions.Add(new Transaction { UserId = "u1", CategoryId = 1, AmountMinor = 123456789012, Date = new DateOnly(2026, 1, 1) });
            await ctx.SaveChangesAsync();
        }

        await using var read = db.NewContext();
        var tx = await read.Transactions.SingleAsync();
        Assert.Equal(123456789012, tx.AmountMinor);
        Assert.Equal(123456789012, await read.Transactions.SumAsync(t => t.AmountMinor));
        Assert.Equal("CAD", tx.Currency);
    }
}
