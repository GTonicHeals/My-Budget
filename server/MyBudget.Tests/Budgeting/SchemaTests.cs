using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MyBudget.Data;
using MyBudget.Features.Budgeting.Domain;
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
