using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MyBudget.Data;
using MyBudget.Features.Budgeting.Domain;
using MyBudget.Features.Budgeting.Dtos;
using MyBudget.Features.Budgeting.Services;
using MyBudget.Tests.Infrastructure;

namespace MyBudget.Tests.Budgeting;

/// <summary>
/// Server-side paging/sorting/filtering for the transactions grid plus Budget-owner scoping of writes.
/// Runs against real SQLite so the EF translation of LIKE search and multi-column ordering executes.
/// </summary>
public class TransactionServiceTests(SqliteInMemoryFixture fx) : IClassFixture<SqliteInMemoryFixture>
{
    private static readonly DateTimeOffset Now = new(2026, 5, 1, 12, 0, 0, TimeSpan.Zero);
    private TransactionService NewService() => new(fx, new FixedTimeProvider(Now), new BudgetingService(fx, new FixedTimeProvider(Now)));

    private int _foodCatId;

    private async Task<(string user, Dictionary<string, int> id)> SeedLedgerAsync(string user)
    {
        await using var ctx = fx.NewContext();
        ctx.Users.Add(new AppUser { Id = user, UserName = user, NormalizedUserName = user.ToUpperInvariant() });
        var food = new Category { UserId = user, Name = "Food", Kind = CategoryKind.Expense };
        var salary = new Category { UserId = user, Name = "Salary", Kind = CategoryKind.Income };
        ctx.Categories.AddRange(food, salary);
        await ctx.SaveChangesAsync();
        _foodCatId = food.Id;

        var rows = new List<Transaction>
        {
            New(user, food.Id, 1_000, new(2026, 1, 5), "Groceries", "Loblaws"),
            New(user, food.Id, 2_000, new(2026, 2, 10), "Bulk", "Costco"),
            New(user, salary.Id, 500_000, new(2026, 3, 1), "Paycheck", merchant: null),
            New(user, food.Id, 3_000, new(2026, 3, 15), "Dinner", "Loblaws"),
            New(user, food.Id, 4_000, new(2026, 4, 1), "transfer", merchant: null, type: TransactionType.Transfer),
        };
        ctx.Transactions.AddRange(rows);
        await ctx.SaveChangesAsync();
        return (user, rows.ToDictionary(r => r.Description!, r => r.Id));
    }

    private static Transaction New(string user, int catId, long minor, DateOnly date, string desc,
        string? merchant, TransactionType type = TransactionType.Standard) => new()
    {
        UserId = user, CategoryId = catId, AmountMinor = minor, Currency = "CAD",
        Date = date, Type = type, Description = desc, Merchant = merchant, CreatedAt = Now,
    };

    [Fact]
    public async Task Pages_the_filtered_set_and_reports_the_full_total()
    {
        var (user, _) = await SeedLedgerAsync("pg-page");

        var page0 = await NewService().GetPagedTransactionsAsync(user, new TransactionQuery(Page: 0, PageSize: 2));

        page0.TotalItems.Should().Be(5);
        page0.Items.Select(t => t.Description).Should().Equal("transfer", "Dinner");
        page0.Items[0].Category.Should().NotBeNull("the category is eager-loaded for the grid");
    }

    [Fact]
    public async Task Single_sort_orders_by_amount_ascending()
    {
        var (user, _) = await SeedLedgerAsync("pg-sort");
        var query = new TransactionQuery(0, 10, Sorts: [new(TransactionSortColumn.Amount, Descending: false)]);

        var items = (await NewService().GetPagedTransactionsAsync(user, query)).Items;

        items.Select(t => t.AmountMinor).Should().BeInAscendingOrder();
        items.First().Description.Should().Be("Groceries");
        items.Last().Description.Should().Be("Paycheck");
    }

    [Fact]
    public async Task Multi_sort_applies_columns_in_order()
    {
        var (user, id) = await SeedLedgerAsync("pg-multi");
        var query = new TransactionQuery(0, 10, Sorts:
        [
            new(TransactionSortColumn.Category, Descending: false),
            new(TransactionSortColumn.Amount, Descending: true),
        ]);

        var items = (await NewService().GetPagedTransactionsAsync(user, query)).Items;

        items.Select(t => t.Id).Should().Equal(
            id["transfer"], id["Dinner"], id["Bulk"], id["Groceries"], id["Paycheck"]);
    }

    [Fact]
    public async Task Search_matches_description_or_merchant_case_insensitively()
    {
        var (user, _) = await SeedLedgerAsync("pg-search");
        var svc = NewService();

        var byMerchant = await svc.GetPagedTransactionsAsync(user, new TransactionQuery(0, 10, Search: "lobl"));
        byMerchant.Items.Select(t => t.Description).Should().BeEquivalentTo("Groceries", "Dinner");

        var byDescription = await svc.GetPagedTransactionsAsync(user, new TransactionQuery(0, 10, Search: "PAYCHECK"));
        byDescription.Items.Should().ContainSingle().Which.Description.Should().Be("Paycheck");
    }

    [Fact]
    public async Task Category_kind_and_date_filters_narrow_the_set()
    {
        var (user, _) = await SeedLedgerAsync("pg-filter");
        var svc = NewService();

        (await svc.GetPagedTransactionsAsync(user, new TransactionQuery(0, 10, CategoryId: _foodCatId))).TotalItems.Should().Be(4);
        (await svc.GetPagedTransactionsAsync(user, new TransactionQuery(0, 10, Kind: CategoryKind.Income))).TotalItems.Should().Be(1);

        var march = await svc.GetPagedTransactionsAsync(user,
            new TransactionQuery(0, 10, DateFrom: new(2026, 3, 1), DateTo: new(2026, 3, 31)));
        march.Items.Select(t => t.Description).Should().BeEquivalentTo("Paycheck", "Dinner");
    }

    [Fact]
    public async Task Paging_is_owner_scoped()
    {
        var (owner, _) = await SeedLedgerAsync("pg-owner");
        await SeedLedgerAsync("pg-intruder");

        (await NewService().GetPagedTransactionsAsync("pg-intruder-nope", new TransactionQuery(0, 10))).TotalItems.Should().Be(0);
        (await NewService().GetPagedTransactionsAsync(owner, new TransactionQuery(0, 10)))
            .Items.Should().OnlyContain(t => t.UserId == owner);
    }

    [Fact]
    public async Task Add_stamps_CreatedAt_from_the_injected_clock()
    {
        var (user, _) = await SeedLedgerAsync("tx-clock");

        var tx = await NewService().AddAsync(user, new TransactionInput(_foodCatId, 12.34m, new DateOnly(2026, 5, 10)));

        tx.CreatedAt.Should().Be(Now);
        tx.AmountMinor.Should().Be(1234);
    }

    [Fact]
    public async Task Add_rejects_sub_cent_and_non_positive_amounts()
    {
        var (user, _) = await SeedLedgerAsync("tx-amount");
        var svc = NewService();

        foreach (var bad in new[] { 12.345m, 0m, -1m, 99_999_999_999_999m })
        {
            var act = () => svc.AddAsync(user, new TransactionInput(_foodCatId, bad, new DateOnly(2026, 5, 10)));
            await act.Should().ThrowAsync<TransactionException>();
        }
    }

    [Fact]
    public async Task Add_rejects_another_users_category()
    {
        var (owner, _) = await SeedLedgerAsync("tx-cat-owner");
        var ownerCat = _foodCatId;
        var (other, _) = await SeedLedgerAsync("tx-cat-other");

        var act = () => NewService().AddAsync(other, new TransactionInput(ownerCat, 5m, new DateOnly(2026, 5, 10)));

        await act.Should().ThrowAsync<TransactionException>();
        owner.Should().NotBe(other);
    }

    [Fact]
    public async Task Delete_and_update_never_touch_another_users_row()
    {
        var (owner, ids) = await SeedLedgerAsync("tx-scope-owner");
        var ownerCat = _foodCatId;
        var (intruder, _) = await SeedLedgerAsync("tx-scope-intruder");
        var svc = NewService();

        (await svc.DeleteAsync(intruder, ids["Dinner"])).Should().BeFalse();
        (await svc.UpdateAsync(intruder, ids["Dinner"], new TransactionInput(_foodCatId, 999m, new DateOnly(2026, 1, 1)))).Should().BeFalse();

        await using var ctx = fx.NewContext();
        var row = await ctx.Transactions.SingleAsync(t => t.Id == ids["Dinner"]);
        row.UserId.Should().Be(owner);
        row.AmountMinor.Should().Be(3_000);
        ownerCat.Should().NotBe(0);
    }
}
