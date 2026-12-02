using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MyBudget.Tests.Infrastructure;
using MyBudget.Features.Budgeting.Domain;
using MyBudget.Features.Budgeting.Dtos;
using MyBudget.Features.Budgeting.Services;

namespace MyBudget.Tests.Budgeting;

public class OwnerScopingTests(SqliteInMemoryFixture fx) : IClassFixture<SqliteInMemoryFixture>
{
    private static readonly TimeProvider Clock = new FixedTimeProvider(new DateTimeOffset(2026, 5, 31, 12, 0, 0, TimeSpan.Zero));

    private async Task<int> SeedTransactionAsync(string userId)
    {
        await using var ctx = fx.NewContext();
        if (!await ctx.Users.AnyAsync(u => u.Id == userId))
            ctx.Users.Add(TestData.User(userId));

        var category = new Category { UserId = userId, Name = $"Cat-{userId}", Kind = CategoryKind.Expense };
        ctx.Categories.Add(category);
        await ctx.SaveChangesAsync();

        var svc = new TransactionService(fx, Clock, new BudgetingService(fx, Clock));
        var tx = await svc.AddAsync(userId, new TransactionInput(category.Id, 12.34m, new DateOnly(2026, 5, 10)));
        return tx.Id;
    }

    [Fact]
    public async Task Paged_list_never_returns_another_users_rows()
    {
        await SeedTransactionAsync("owner-a");
        await SeedTransactionAsync("intruder-a");

        var rows = (await new TransactionService(fx, Clock, new BudgetingService(fx, Clock))
            .GetPagedTransactionsAsync("owner-a", new TransactionQuery(Page: 0, PageSize: 50))).Items;

        rows.Should().NotBeEmpty();
        rows.Should().OnlyContain(t => t.UserId == "owner-a");
    }

    [Fact]
    public async Task Delete_cannot_remove_another_users_transaction()
    {
        var ownerTxId = await SeedTransactionAsync("owner-b");
        await SeedTransactionAsync("intruder-b");

        await using (var ctx = fx.NewContext())
        {
            var deleted = await new TransactionService(fx, Clock, new BudgetingService(fx, Clock)).DeleteAsync("intruder-b", ownerTxId);
            deleted.Should().BeFalse("the intruder does not own that row");
        }

        // The owner's row must still be there.
        await using (var ctx = fx.NewContext())
        {
            (await ctx.Transactions.AnyAsync(t => t.Id == ownerTxId)).Should().BeTrue();
        }
    }

    [Fact]
    public async Task Update_cannot_mutate_another_users_transaction()
    {
        var ownerTxId = await SeedTransactionAsync("owner-c");

        await using (var ctx = fx.NewContext())
        {
            var updated = await new TransactionService(fx, Clock, new BudgetingService(fx, Clock))
                .UpdateAsync("intruder-c", ownerTxId, new TransactionInput(0, 999m, new DateOnly(2026, 1, 1)));
            updated.Should().BeFalse();
        }

        await using (var ctx = fx.NewContext())
        {
            var row = await ctx.Transactions.SingleAsync(t => t.Id == ownerTxId);
            row.AmountMinor.Should().Be(1234, "the unauthorized update must not have applied");
        }
    }
}
