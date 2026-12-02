using Microsoft.Extensions.Logging.Abstractions;
using FluentAssertions;
using Microsoft.EntityFrameworkCore.Diagnostics;
using MyBudget.Data;
using Microsoft.EntityFrameworkCore;
using MyBudget.Features.Budgeting.Domain;
using MyBudget.Features.Budgeting.Dtos;
using MyBudget.Features.Budgeting.Services;
using MyBudget.Tests.Infrastructure;

namespace MyBudget.Tests.Budgeting;

/// <summary>Schedule arithmetic and the generation engine, against real SQLite.</summary>
public class RecurringScheduleTests(SqliteInMemoryFixture fx) : IClassFixture<SqliteInMemoryFixture>
{
    private static readonly DateTimeOffset Start = new(2027, 1, 31, 9, 0, 0, TimeSpan.Zero);

    private static DateOnly D(int y, int m, int d) => new(y, m, d);

    private async Task<int> SeedAsync(string userId, CategoryKind kind = CategoryKind.Income)
    {
        await using var ctx = fx.NewContext();
        ctx.Users.Add(TestData.User(userId));
        var category = new Category { UserId = userId, Name = "Cat", Kind = kind };
        ctx.Categories.Add(category);
        await ctx.SaveChangesAsync();
        return category.Id;
    }

    // Items older than the one-year start-date limit can't be created through the service; seed them directly.
    private async Task<int> SeedOldItemAsync(string userId, int categoryId, RecurrenceFrequency f, DateOnly start)
    {
        await using var ctx = fx.NewContext();
        var item = new RecurringTransaction
        {
            UserId = userId, CreatedByUserId = userId, CategoryId = categoryId, AmountMinor = 1000,
            Frequency = f, StartDate = start, NextDueDate = start,
        };
        ctx.RecurringTransactions.Add(item);
        await ctx.SaveChangesAsync();
        return item.Id;
    }

    private static RecurringTransactionInput Input(int categoryId, RecurrenceFrequency f, DateOnly start, decimal amount = 10m) =>
        new(categoryId, amount, f, start);

    // ---- Advance (pure step) ----

    [Fact]
    public void Weekly_advances_7_days() =>
        RecurringTransaction.Advance(D(2027, 1, 1), RecurrenceFrequency.Weekly).Should().Be(D(2027, 1, 8));

    [Fact]
    public void BiWeekly_advances_14_days() =>
        RecurringTransaction.Advance(D(2027, 1, 1), RecurrenceFrequency.BiWeekly).Should().Be(D(2027, 1, 15));

    [Fact]
    public void Annual_Feb_29_in_non_leap_year()
    {
        // Pins the source: Advance clamps to Feb 28 in a non-leap year.
        RecurringTransaction.Advance(D(2028, 2, 29), RecurrenceFrequency.Annually).Should().Be(D(2029, 2, 28));
        // Anchored to the start date, the leap day returns in the next leap year.
        RecurringTransaction.NextAfter(D(2029, 2, 28), RecurrenceFrequency.Annually, D(2028, 2, 29)).Should().Be(D(2030, 2, 28));
        RecurringTransaction.NextAfter(D(2031, 2, 28), RecurrenceFrequency.Annually, D(2028, 2, 29)).Should().Be(D(2032, 2, 29));
    }

    [Fact]
    public void Advance_alone_drifts_at_month_end_which_is_why_generation_anchors_to_the_start_date()
    {
        // Pins the source's pure step: Jan 31 -> Feb 28 -> Mar 28.
        var feb = RecurringTransaction.Advance(D(2027, 1, 31), RecurrenceFrequency.Monthly);
        feb.Should().Be(D(2027, 2, 28));
        RecurringTransaction.Advance(feb, RecurrenceFrequency.Monthly).Should().Be(D(2027, 3, 28));
    }

    [Fact]
    public void Monthly_from_Jan_31_keeps_month_end()
    {
        var start = D(2027, 1, 31);
        var feb = RecurringTransaction.NextAfter(start, RecurrenceFrequency.Monthly, start);
        feb.Should().Be(D(2027, 2, 28));
        var mar = RecurringTransaction.NextAfter(feb, RecurrenceFrequency.Monthly, start);
        mar.Should().Be(D(2027, 3, 31));
        RecurringTransaction.NextAfter(mar, RecurrenceFrequency.Monthly, start).Should().Be(D(2027, 4, 30));
    }

    [Fact]
    public async Task Generated_monthly_transactions_from_Jan_31_land_on_month_end()
    {
        const string user = "rs-monthend";
        var cat = await SeedAsync(user);
        var clock = new FixedTimeProvider(new DateTimeOffset(2027, 3, 31, 9, 0, 0, TimeSpan.Zero));
        var svc = new RecurringTransactionService(fx, clock, NullLogger<RecurringTransactionService>.Instance);
        await svc.AddAsync(user, Input(cat, RecurrenceFrequency.Monthly, D(2027, 1, 31)));

        (await svc.GenerateDueForUserAsync(user)).Should().Be(3);

        await using var ctx = fx.NewContext();
        var dates = await ctx.Transactions.Where(t => t.UserId == user).OrderBy(t => t.Date).Select(t => t.Date).ToListAsync();
        dates.Should().Equal(D(2027, 1, 31), D(2027, 2, 28), D(2027, 3, 31));
    }

    // ---- Generation ----

    [Fact]
    public async Task Generation_is_idempotent_within_a_day()
    {
        const string user = "rs-idem";
        var cat = await SeedAsync(user);
        var svc = new RecurringTransactionService(fx, new FixedTimeProvider(Start), NullLogger<RecurringTransactionService>.Instance);
        await svc.AddAsync(user, Input(cat, RecurrenceFrequency.Weekly, D(2027, 1, 17)));

        // Due Jan 17, 24, 31.
        (await svc.GenerateDueForUserAsync(user)).Should().Be(3);
        (await svc.GenerateDueForUserAsync(user)).Should().Be(0);

        await using var ctx = fx.NewContext();
        (await ctx.Transactions.CountAsync(t => t.UserId == user)).Should().Be(3);
    }

    [Fact]
    public async Task Generated_transactions_are_standard_in_the_items_category_stamped_with_the_creator()
    {
        const string user = "rs-shape";
        var cat = await SeedAsync(user);
        var svc = new RecurringTransactionService(fx, new FixedTimeProvider(Start), NullLogger<RecurringTransactionService>.Instance);
        var item = await svc.AddAsync(user, new RecurringTransactionInput(cat, 12.34m, RecurrenceFrequency.Weekly, D(2027, 1, 31), "CAD", "Rent", "Landlord"));
        item.CreatedByUserId.Should().Be(user);

        await svc.GenerateDueForUserAsync(user);

        await using var ctx = fx.NewContext();
        var t = await ctx.Transactions.SingleAsync(x => x.UserId == user);
        t.Type.Should().Be(TransactionType.Standard);
        t.CategoryId.Should().Be(cat);
        t.AmountMinor.Should().Be(1234);
        t.Date.Should().Be(D(2027, 1, 31));
        t.Description.Should().Be("Rent");
        t.Merchant.Should().Be("Landlord");
        t.CreatedByUserId.Should().Be(user);
    }

    [Fact]
    public async Task Catch_up_is_capped()
    {
        const string user = "rs-cap";
        var cat = await SeedAsync(user);
        var svc = new RecurringTransactionService(fx, new FixedTimeProvider(Start), NullLogger<RecurringTransactionService>.Instance);
        // Weekly for 10 years is ~526 steps, more than the cap.
        await SeedOldItemAsync(user, cat, RecurrenceFrequency.Weekly, D(2017, 1, 1));

        (await svc.GenerateDueForUserAsync(user)).Should().Be(RecurringTransactionService.MaxCatchUpPerProfile);

        await using var ctx = fx.NewContext();
        (await ctx.Transactions.CountAsync(t => t.UserId == user)).Should().Be(RecurringTransactionService.MaxCatchUpPerProfile);
        // The remainder stays due and is picked up by the next pass (the cap is per pass, not a skip).
        var item = await ctx.RecurringTransactions.SingleAsync(r => r.UserId == user);
        item.NextDueDate.Should().BeOnOrBefore(D(2027, 1, 31));
        (await svc.GenerateDueForUserAsync(user)).Should().BeGreaterThan(0);
    }

    [Fact]
    public async Task Two_years_overdue_weekly_backfills_every_missed_week()
    {
        const string user = "rs-2y";
        var cat = await SeedAsync(user);
        var svc = new RecurringTransactionService(fx, new FixedTimeProvider(Start), NullLogger<RecurringTransactionService>.Instance);
        await SeedOldItemAsync(user, cat, RecurrenceFrequency.Weekly, D(2025, 1, 31));

        // Under the cap (104 weeks + today), so it backfills them all.
        (await svc.GenerateDueForUserAsync(user)).Should().Be(105);
    }

    [Fact]
    public async Task Reactivated_item_resumes_from_today_without_backfill()
    {
        // Pausing does not move NextDueDate, but re-activating skips ahead (anchored to the start date) to the
        // first occurrence on or after today, generating nothing for the paused months in between.
        const string user = "rs-react";
        var cat = await SeedAsync(user);
        var clock = new FixedTimeProvider(new DateTimeOffset(2027, 1, 1, 9, 0, 0, TimeSpan.Zero));
        var svc = new RecurringTransactionService(fx, clock, NullLogger<RecurringTransactionService>.Instance);
        var item = await svc.AddAsync(user, Input(cat, RecurrenceFrequency.Monthly, D(2027, 1, 1)));
        (await svc.GenerateDueForUserAsync(user)).Should().Be(1);

        await svc.SetActiveAsync(user, item.Id, false);
        clock.Now = new DateTimeOffset(2027, 4, 15, 9, 0, 0, TimeSpan.Zero);
        (await svc.GenerateDueForUserAsync(user)).Should().Be(0);
        await using (var paused = fx.NewContext())
            (await paused.RecurringTransactions.SingleAsync(r => r.Id == item.Id)).NextDueDate.Should().Be(D(2027, 2, 1), "pausing doesn't move dates");

        await svc.SetActiveAsync(user, item.Id, true);
        (await svc.GenerateDueForUserAsync(user)).Should().Be(0, "the next occurrence is May 1");

        clock.Now = new DateTimeOffset(2027, 5, 1, 9, 0, 0, TimeSpan.Zero);
        (await svc.GenerateDueForUserAsync(user)).Should().Be(1);

        await using var ctx = fx.NewContext();
        var dates = await ctx.Transactions.Where(t => t.UserId == user).OrderBy(t => t.Date).Select(t => t.Date).ToListAsync();
        dates.Should().Equal(D(2027, 1, 1), D(2027, 5, 1));
    }

    [Fact]
    public async Task Reactivating_on_a_due_date_generates_today_only_and_toggling_an_active_item_moves_nothing()
    {
        const string user = "rs-react2";
        var cat = await SeedAsync(user);
        var clock = new FixedTimeProvider(new DateTimeOffset(2027, 1, 31, 9, 0, 0, TimeSpan.Zero));
        var svc = new RecurringTransactionService(fx, clock, NullLogger<RecurringTransactionService>.Instance);
        var item = await svc.AddAsync(user, Input(cat, RecurrenceFrequency.Monthly, D(2027, 1, 31)));
        await svc.SetActiveAsync(user, item.Id, false);
        clock.Now = new DateTimeOffset(2027, 4, 30, 9, 0, 0, TimeSpan.Zero);

        await svc.SetActiveAsync(user, item.Id, true);
        (await svc.GenerateDueForUserAsync(user)).Should().Be(1, "Apr 30 is the month-end occurrence anchored to Jan 31");

        await svc.SetActiveAsync(user, item.Id, true); // already active: no date change
        await using var ctx = fx.NewContext();
        (await ctx.RecurringTransactions.SingleAsync(r => r.Id == item.Id)).NextDueDate.Should().Be(D(2027, 5, 31));
        (await ctx.Transactions.SingleAsync(t => t.UserId == user)).Date.Should().Be(D(2027, 4, 30));
    }

    // ---- Start date limits ----

    [Fact]
    public async Task Missing_start_date_is_rejected()
    {
        const string user = "rs-nostart";
        var cat = await SeedAsync(user);
        var svc = new RecurringTransactionService(fx, new FixedTimeProvider(Start), NullLogger<RecurringTransactionService>.Instance);

        var act = () => svc.AddAsync(user, Input(cat, RecurrenceFrequency.Weekly, default));

        (await act.Should().ThrowAsync<RecurringTransactionException>()).WithMessage("Pick a start date within the last year.");
        await using var ctx = fx.NewContext();
        (await ctx.RecurringTransactions.AnyAsync(r => r.UserId == user)).Should().BeFalse();
    }

    [Fact]
    public async Task Start_date_more_than_a_year_ago_is_rejected_and_exactly_a_year_ago_is_allowed()
    {
        const string user = "rs-startlimit";
        var cat = await SeedAsync(user);
        var svc = new RecurringTransactionService(fx, new FixedTimeProvider(Start), NullLogger<RecurringTransactionService>.Instance);

        var tooOld = () => svc.AddAsync(user, Input(cat, RecurrenceFrequency.Weekly, D(2025, 1, 31)));
        (await tooOld.Should().ThrowAsync<RecurringTransactionException>()).WithMessage("Pick a start date within the last year.");
        var justOld = () => svc.AddAsync(user, Input(cat, RecurrenceFrequency.Weekly, D(2026, 1, 30)));
        (await justOld.Should().ThrowAsync<RecurringTransactionException>()).WithMessage("Pick a start date within the last year.");

        await svc.AddAsync(user, Input(cat, RecurrenceFrequency.Weekly, D(2026, 1, 31)));
    }

    [Fact]
    public async Task Update_checks_the_start_date_only_when_it_changes()
    {
        const string user = "rs-startupd";
        var cat = await SeedAsync(user);
        var id = await SeedOldItemAsync(user, cat, RecurrenceFrequency.Weekly, D(2024, 1, 1));
        var svc = new RecurringTransactionService(fx, new FixedTimeProvider(Start), NullLogger<RecurringTransactionService>.Instance);

        (await svc.UpdateAsync(user, id, Input(cat, RecurrenceFrequency.Weekly, D(2024, 1, 1), 99m))).Should().BeTrue();

        var moved = () => svc.UpdateAsync(user, id, Input(cat, RecurrenceFrequency.Weekly, D(2024, 1, 8)));
        (await moved.Should().ThrowAsync<RecurringTransactionException>()).WithMessage("Pick a start date within the last year.");
    }

    [Fact]
    public async Task Undefined_frequency_is_rejected()
    {
        const string user = "rs-badfreq";
        var cat = await SeedAsync(user);
        var svc = new RecurringTransactionService(fx, new FixedTimeProvider(Start), NullLogger<RecurringTransactionService>.Instance);

        var act = () => svc.AddAsync(user, Input(cat, (RecurrenceFrequency)9, D(2027, 1, 31)));

        (await act.Should().ThrowAsync<RecurringTransactionException>()).WithMessage("Pick how often it repeats.");
    }

    // ---- Editing the schedule after generation has begun ----

    [Fact]
    public async Task Weekly_item_moved_from_Monday_to_Wednesday_continues_on_Wednesdays()
    {
        const string user = "rs-edit-week";
        var cat = await SeedAsync(user);
        var clock = new FixedTimeProvider(new DateTimeOffset(2027, 1, 18, 9, 0, 0, TimeSpan.Zero)); // Monday
        var svc = new RecurringTransactionService(fx, clock, NullLogger<RecurringTransactionService>.Instance);
        var item = await svc.AddAsync(user, Input(cat, RecurrenceFrequency.Weekly, D(2027, 1, 18)));
        (await svc.GenerateDueForUserAsync(user)).Should().Be(1);

        (await svc.UpdateAsync(user, item.Id, Input(cat, RecurrenceFrequency.Weekly, D(2027, 1, 13)))).Should().BeTrue(); // a Wednesday
        clock.Now = new DateTimeOffset(2027, 2, 3, 9, 0, 0, TimeSpan.Zero);
        await svc.GenerateDueForUserAsync(user);

        await using var ctx = fx.NewContext();
        var dates = await ctx.Transactions.Where(t => t.UserId == user).OrderBy(t => t.Date).Select(t => t.Date).ToListAsync();
        dates.Should().Equal(D(2027, 1, 18), D(2027, 1, 20), D(2027, 1, 27), D(2027, 2, 3));
    }

    [Fact]
    public async Task Monthly_item_moved_from_the_1st_to_the_15th_does_not_generate_on_the_1st()
    {
        const string user = "rs-edit-month";
        var cat = await SeedAsync(user);
        var clock = new FixedTimeProvider(new DateTimeOffset(2027, 1, 1, 9, 0, 0, TimeSpan.Zero));
        var svc = new RecurringTransactionService(fx, clock, NullLogger<RecurringTransactionService>.Instance);
        var item = await svc.AddAsync(user, Input(cat, RecurrenceFrequency.Monthly, D(2027, 1, 1)));
        (await svc.GenerateDueForUserAsync(user)).Should().Be(1);

        (await svc.UpdateAsync(user, item.Id, Input(cat, RecurrenceFrequency.Monthly, D(2027, 1, 15)))).Should().BeTrue();
        clock.Now = new DateTimeOffset(2027, 2, 20, 9, 0, 0, TimeSpan.Zero);
        await svc.GenerateDueForUserAsync(user);

        await using var ctx = fx.NewContext();
        var dates = await ctx.Transactions.Where(t => t.UserId == user).OrderBy(t => t.Date).Select(t => t.Date).ToListAsync();
        dates.Should().Equal(D(2027, 1, 1), D(2027, 1, 15), D(2027, 2, 15));
    }

    [Fact]
    public async Task Start_date_moved_into_the_future_after_generation_waits_for_it()
    {
        const string user = "rs-edit-future";
        var cat = await SeedAsync(user);
        var clock = new FixedTimeProvider(new DateTimeOffset(2027, 1, 1, 9, 0, 0, TimeSpan.Zero));
        var svc = new RecurringTransactionService(fx, clock, NullLogger<RecurringTransactionService>.Instance);
        var item = await svc.AddAsync(user, Input(cat, RecurrenceFrequency.Monthly, D(2027, 1, 1)));
        await svc.GenerateDueForUserAsync(user);

        await svc.UpdateAsync(user, item.Id, Input(cat, RecurrenceFrequency.Monthly, D(2027, 3, 10)));

        (await svc.GenerateDueForUserAsync(user)).Should().Be(0);
        await using var ctx = fx.NewContext();
        (await ctx.RecurringTransactions.SingleAsync(r => r.Id == item.Id)).NextDueDate.Should().Be(D(2027, 3, 10));
    }

    [Fact]
    public async Task Changing_frequency_after_generation_recomputes_the_next_date_from_the_start_date()
    {
        const string user = "rs-edit-freq";
        var cat = await SeedAsync(user);
        var clock = new FixedTimeProvider(new DateTimeOffset(2027, 1, 15, 9, 0, 0, TimeSpan.Zero));
        var svc = new RecurringTransactionService(fx, clock, NullLogger<RecurringTransactionService>.Instance);
        var item = await svc.AddAsync(user, Input(cat, RecurrenceFrequency.Weekly, D(2027, 1, 1)));
        await svc.GenerateDueForUserAsync(user); // Jan 1, 8, 15; next Jan 22

        await svc.UpdateAsync(user, item.Id, Input(cat, RecurrenceFrequency.Monthly, D(2027, 1, 1)));

        await using var ctx = fx.NewContext();
        (await ctx.RecurringTransactions.SingleAsync(r => r.Id == item.Id)).NextDueDate.Should().Be(D(2027, 2, 1));
    }

    [Fact]
    public async Task Editing_amount_without_touching_the_schedule_leaves_dates_alone()
    {
        const string user = "rs-edit-amount";
        var cat = await SeedAsync(user);
        var clock = new FixedTimeProvider(new DateTimeOffset(2027, 1, 15, 9, 0, 0, TimeSpan.Zero));
        var svc = new RecurringTransactionService(fx, clock, NullLogger<RecurringTransactionService>.Instance);
        var item = await svc.AddAsync(user, Input(cat, RecurrenceFrequency.Weekly, D(2027, 1, 1)));
        await svc.GenerateDueForUserAsync(user);

        await svc.UpdateAsync(user, item.Id, Input(cat, RecurrenceFrequency.Weekly, D(2027, 1, 1), 55m));

        await using var ctx = fx.NewContext();
        (await ctx.RecurringTransactions.SingleAsync(r => r.Id == item.Id)).NextDueDate.Should().Be(D(2027, 1, 22));
    }

    [Fact]
    public async Task Inactive_items_do_not_generate()
    {
        const string user = "rs-inactive";
        var cat = await SeedAsync(user);
        var svc = new RecurringTransactionService(fx, new FixedTimeProvider(Start), NullLogger<RecurringTransactionService>.Instance);
        var item = await svc.AddAsync(user, Input(cat, RecurrenceFrequency.Weekly, D(2027, 1, 24)));
        await svc.SetActiveAsync(user, item.Id, false);

        (await svc.GenerateDueForUserAsync(user)).Should().Be(0);

        await using var ctx = fx.NewContext();
        (await ctx.Transactions.CountAsync(t => t.UserId == user)).Should().Be(0);
    }

    [Fact]
    public async Task Other_users_items_never_generate_into_my_ledger()
    {
        var catMine = await SeedAsync("rs-mine");
        var catTheirs = await SeedAsync("rs-theirs");
        var svc = new RecurringTransactionService(fx, new FixedTimeProvider(Start), NullLogger<RecurringTransactionService>.Instance);
        await svc.AddAsync("rs-mine", Input(catMine, RecurrenceFrequency.Weekly, D(2027, 1, 31)));
        await svc.AddAsync("rs-theirs", Input(catTheirs, RecurrenceFrequency.Weekly, D(2027, 1, 31)));

        (await svc.GenerateDueForUserAsync("rs-mine")).Should().Be(1);

        await using var ctx = fx.NewContext();
        (await ctx.Transactions.CountAsync(t => t.UserId == "rs-mine")).Should().Be(1);
        (await ctx.Transactions.CountAsync(t => t.UserId == "rs-theirs")).Should().Be(0);
    }

    // Note: the interceptor runs a second full save while A's save is starting. That relies on EF beginning A's
    // transaction only after SavingChangesAsync returns, so B can use the shared in-memory connection first.
    // Forces the race deterministically: pass A reads the due item, and just before A saves, an interceptor
    // runs a full pass B (separate context) that generates and commits the same occurrences. A's save then
    // hits the NextDueDate concurrency token, discards its work, re-reads and finds nothing left to do.
    [Fact]
    public async Task Overlapping_passes_do_not_double_generate()
    {
        const string user = "rs-race";
        var cat = await SeedAsync(user);
        var clock = new FixedTimeProvider(Start);
        var plain = new RecurringTransactionService(fx, clock, NullLogger<RecurringTransactionService>.Instance);
        await plain.AddAsync(user, Input(cat, RecurrenceFrequency.Weekly, D(2027, 1, 17))); // due Jan 17, 24, 31

        var interceptor = new RunOnceBeforeSave(() => plain.GenerateDueForUserAsync(user));
        var racing = new RecurringTransactionService(new InterceptingFactory(fx, interceptor), clock, NullLogger<RecurringTransactionService>.Instance);

        var createdByLoser = await racing.GenerateDueForUserAsync(user);

        interceptor.Ran.Should().BeTrue("pass B must have committed between A's read and A's save");
        interceptor.InnerResult.Should().Be(3);
        createdByLoser.Should().Be(0, "A lost the race; its retry finds nothing due");
        await using var ctx = fx.NewContext();
        (await ctx.Transactions.CountAsync(t => t.UserId == user)).Should().Be(3);
    }

    private sealed class RunOnceBeforeSave(Func<Task<int>> other) : SaveChangesInterceptor
    {
        public bool Ran { get; private set; }
        public int InnerResult { get; private set; }

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken ct = default)
        {
            if (!Ran)
            {
                Ran = true;
                InnerResult = await other();
            }
            return result;
        }
    }

    private sealed class InterceptingFactory(SqliteInMemoryFixture inner, IInterceptor interceptor) : IDbContextFactory<AppDbContext>
    {
        public AppDbContext CreateDbContext() => inner.CreateDbContext(interceptor);
    }
}
