using Microsoft.Extensions.Logging.Abstractions;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MyBudget.Features.Budgeting.Domain;
using MyBudget.Features.Budgeting.Dtos;
using MyBudget.Features.Budgeting.Services;
using MyBudget.Tests.Infrastructure;

namespace MyBudget.Tests.Budgeting;

public class RecurringTransactionTests(SqliteInMemoryFixture fx) : IClassFixture<SqliteInMemoryFixture>
{
    private static readonly DateTimeOffset Now = new(2026, 1, 29, 9, 0, 0, TimeSpan.Zero);
    private static DateOnly Today => DateOnly.FromDateTime(Now.UtcDateTime);

    private RecurringTransactionService NewService() => new(fx, new FixedTimeProvider(Now), NullLogger<RecurringTransactionService>.Instance);

    private async Task<int> SeedAsync(string userId, string name = "Salary", CategoryKind kind = CategoryKind.Income, bool archived = false)
    {
        await using var ctx = fx.NewContext();
        if (!await ctx.Users.AnyAsync(u => u.Id == userId))
            ctx.Users.Add(TestData.User(userId));
        var category = new Category { UserId = userId, Name = name, Kind = kind, IsArchived = archived };
        ctx.Categories.Add(category);
        await ctx.SaveChangesAsync();
        return category.Id;
    }

    [Fact]
    public async Task Generate_catches_up_all_missed_occurrences_and_advances_schedule()
    {
        const string user = "rt-catchup";
        var categoryId = await SeedAsync(user);
        var svc = NewService();

        await svc.AddAsync(user, new RecurringTransactionInput(categoryId, 1000m, RecurrenceFrequency.BiWeekly, Today.AddDays(-28)));

        (await svc.GenerateDueForUserAsync(user)).Should().Be(3);

        await using var ctx = fx.NewContext();
        var txns = await ctx.Transactions.Where(t => t.UserId == user).OrderBy(t => t.Date).ToListAsync();
        txns.Select(t => t.Date).Should().Equal(Today.AddDays(-28), Today.AddDays(-14), Today);
        txns.Should().OnlyContain(t => t.AmountMinor == 100_000 && t.CategoryId == categoryId);

        var profile = await ctx.RecurringTransactions.SingleAsync(r => r.UserId == user);
        profile.LastGeneratedDate.Should().Be(Today);
        profile.NextDueDate.Should().Be(Today.AddDays(14));
    }

    [Fact]
    public async Task GenerateAllDue_is_owner_scoped_across_users()
    {
        var catA = await SeedAsync("rt-all-a");
        var catB = await SeedAsync("rt-all-b");
        var svc = NewService();
        await svc.AddAsync("rt-all-a", new RecurringTransactionInput(catA, 10m, RecurrenceFrequency.Weekly, Today));
        await svc.AddAsync("rt-all-b", new RecurringTransactionInput(catB, 20m, RecurrenceFrequency.Weekly, Today));

        (await svc.GenerateAllDueAsync()).Should().BeGreaterThanOrEqualTo(2);

        await using var ctx = fx.NewContext();
        (await ctx.Transactions.CountAsync(t => t.UserId == "rt-all-a")).Should().Be(1);
        (await ctx.Transactions.CountAsync(t => t.UserId == "rt-all-b")).Should().Be(1);
    }

    [Fact]
    public async Task Add_rejects_someone_elses_or_archived_category_and_bad_amounts()
    {
        const string user = "rt-validate";
        var mine = await SeedAsync(user);
        var archived = await SeedAsync(user, "Old", archived: true);
        var theirs = await SeedAsync("rt-validate-other");
        var svc = NewService();

        foreach (var cat in new[] { theirs, archived, 99999 })
        {
            var act = () => svc.AddAsync(user, new RecurringTransactionInput(cat, 5m, RecurrenceFrequency.Weekly, Today));
            (await act.Should().ThrowAsync<RecurringTransactionException>()).WithMessage("Pick one of your own categories.");
        }
        foreach (var amount in new[] { 0m, -1m, 1.005m })
        {
            var act = () => svc.AddAsync(user, new RecurringTransactionInput(mine, amount, RecurrenceFrequency.Weekly, Today));
            await act.Should().ThrowAsync<RecurringTransactionException>();
        }

        await using var ctx = fx.NewContext();
        (await ctx.RecurringTransactions.CountAsync(r => r.UserId == user)).Should().Be(0);
    }

    [Fact]
    public async Task Update_changes_fields_reanchors_when_nothing_generated_and_is_owner_scoped()
    {
        const string user = "rt-update";
        var cat = await SeedAsync(user);
        var cat2 = await SeedAsync(user, "Other");
        var svc = NewService();
        var item = await svc.AddAsync(user, new RecurringTransactionInput(cat, 10m, RecurrenceFrequency.Weekly, Today.AddDays(5)));

        var newStart = Today.AddDays(9);
        (await svc.UpdateAsync(user, item.Id, new RecurringTransactionInput(cat2, 25.5m, RecurrenceFrequency.Monthly, newStart, Description: "Rent"))).Should().BeTrue();
        (await svc.UpdateAsync("rt-someone-else", item.Id, new RecurringTransactionInput(cat2, 1m, RecurrenceFrequency.Weekly, Today))).Should().BeFalse();

        var row = (await svc.GetAllAsync(user)).Single();
        row.CategoryId.Should().Be(cat2);
        row.AmountMinor.Should().Be(2550);
        row.Frequency.Should().Be(RecurrenceFrequency.Monthly);
        row.NextDueDate.Should().Be(newStart);
        row.Description.Should().Be("Rent");
    }

    [Fact]
    public async Task Update_with_unchanged_archived_category_is_allowed()
    {
        const string user = "rt-archived-keep";
        var cat = await SeedAsync(user);
        var svc = NewService();
        var item = await svc.AddAsync(user, new RecurringTransactionInput(cat, 10m, RecurrenceFrequency.Weekly, Today.AddDays(3)));
        await using (var ctx = fx.NewContext())
        {
            (await ctx.Categories.SingleAsync(c => c.Id == cat)).IsArchived = true;
            await ctx.SaveChangesAsync();
        }

        (await svc.UpdateAsync(user, item.Id, new RecurringTransactionInput(cat, 11m, RecurrenceFrequency.Weekly, Today.AddDays(3)))).Should().BeTrue();
    }

    [Fact]
    public async Task SetActive_and_Delete_are_owner_scoped()
    {
        const string user = "rt-own";
        var cat = await SeedAsync(user);
        var svc = NewService();
        var item = await svc.AddAsync(user, new RecurringTransactionInput(cat, 10m, RecurrenceFrequency.Weekly, Today));

        (await svc.SetActiveAsync("rt-own-other", item.Id, false)).Should().BeFalse();
        (await svc.DeleteAsync("rt-own-other", item.Id)).Should().BeFalse();
        (await svc.SetActiveAsync(user, item.Id, false)).Should().BeTrue();
        (await svc.GetAllAsync(user)).Single().IsActive.Should().BeFalse();
        (await svc.DeleteAsync(user, item.Id)).Should().BeTrue();
        (await svc.GetAllAsync(user)).Should().BeEmpty();
    }

    [Fact]
    public async Task Upcoming_bills_are_active_expenses_in_window_sorted_by_date()
    {
        const string user = "rt-upcoming";
        var rent = await SeedAsync(user, "Rent", CategoryKind.Expense);
        var pay = await SeedAsync(user, "Pay", CategoryKind.Income);
        var svc = NewService();
        await svc.AddAsync(user, new RecurringTransactionInput(rent, 30m, RecurrenceFrequency.Monthly, Today.AddDays(20), Description: "Gym"));
        await svc.AddAsync(user, new RecurringTransactionInput(rent, 900m, RecurrenceFrequency.Monthly, Today, Merchant: "Landlord"));
        await svc.AddAsync(user, new RecurringTransactionInput(rent, 5m, RecurrenceFrequency.Monthly, Today.AddDays(46)));      // outside window
        await svc.AddAsync(user, new RecurringTransactionInput(rent, 5m, RecurrenceFrequency.Monthly, Today.AddDays(-1)));      // overdue, not upcoming
        await svc.AddAsync(user, new RecurringTransactionInput(pay, 2000m, RecurrenceFrequency.Monthly, Today.AddDays(3)));      // income
        var paused = await svc.AddAsync(user, new RecurringTransactionInput(rent, 7m, RecurrenceFrequency.Monthly, Today.AddDays(2)));
        await svc.SetActiveAsync(user, paused.Id, false);

        var bills = await svc.GetUpcomingBillsAsync(user, 45);

        bills.Select(b => (b.Name, b.Category, b.Date, b.AmountMinor)).Should().Equal(
            ("Landlord", "Rent", Today, 90_000L),
            ("Gym", "Rent", Today.AddDays(20), 3_000L));
        (await svc.GetUpcomingBillsAsync(user, 0)).Should().BeEmpty();
    }
}
