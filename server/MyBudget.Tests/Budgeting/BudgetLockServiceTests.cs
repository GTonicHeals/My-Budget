using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MyBudget.Data;
using MyBudget.Features.Budgeting.Domain;
using MyBudget.Features.Budgeting.Services;
using MyBudget.Tests.Infrastructure;

namespace MyBudget.Tests.Budgeting;

/// <summary>Lock marker for the (server-authoritative) next month in the owner's time zone. Locking never freezes the plan.</summary>
public class BudgetLockServiceTests : IClassFixture<SqliteInMemoryFixture>
{
    private readonly SqliteInMemoryFixture _fx;
    public BudgetLockServiceTests(SqliteInMemoryFixture fx) => _fx = fx;

    private static readonly DateTimeOffset MidJune = new(2026, 6, 15, 12, 0, 0, TimeSpan.Zero);

    private BudgetLockService NewService(FixedTimeProvider clock) => new(_fx, clock);

    [Fact]
    public async Task Lock_then_unlock_toggles_the_marker_for_next_month_only()
    {
        var svc = NewService(new FixedTimeProvider(MidJune));
        var user = await SeedUserAsync();

        var locked = await svc.LockNextMonthAsync(user, true);

        locked.Year.Should().Be(2026);
        locked.Month.Should().Be(7);
        locked.MonthLabel.Should().Be("July 2026");
        locked.Locked.Should().BeTrue();

        await using (var db = _fx.CreateDbContext())
        {
            var rows = await db.BudgetMonthLocks.Where(l => l.UserId == user).ToListAsync();
            rows.Should().ContainSingle();
            rows[0].Month.Should().Be(7);
            rows[0].LockedAt.Should().NotBeNull();
            rows[0].LockedAuto.Should().BeFalse();
        }

        (await svc.LockNextMonthAsync(user, false)).Locked.Should().BeFalse();
        await using (var db = _fx.CreateDbContext())
            (await db.BudgetMonthLocks.SingleAsync(l => l.UserId == user)).LockedAt.Should().BeNull();
    }

    [Fact]
    public void NextMonth_rolls_over_the_year()
    {
        BudgetLockService.NextMonth(new DateOnly(2026, 12, 31)).Should().Be((2027, 1));
        BudgetLockService.NextMonth(new DateOnly(2026, 1, 31)).Should().Be((2026, 2));
    }

    [Fact]
    public async Task Next_month_follows_the_owners_time_zone()
    {
        // 8 pm on Jan 31 in New York: already Feb 1 in UTC, but next month is still February.
        var svc = NewService(new FixedTimeProvider(new DateTimeOffset(2027, 2, 1, 1, 0, 0, TimeSpan.Zero)));
        var user = await SeedUserAsync();
        await using (var db = _fx.CreateDbContext())
        {
            (await db.Users.SingleAsync(u => u.Id == user)).TimeZone = "America/New_York";
            await db.SaveChangesAsync();
        }

        var status = await svc.LockNextMonthAsync(user, true);

        (status.Year, status.Month).Should().Be((2027, 2));
    }

    [Fact]
    public async Task Locking_is_allowed_with_nothing_assigned_and_does_not_freeze_the_plan()
    {
        var svc = NewService(new FixedTimeProvider(MidJune));
        var user = await SeedUserAsync();
        var catId = await SeedExpenseCategoryAsync(user);

        (await svc.LockNextMonthAsync(user, true)).Locked.Should().BeTrue();

        await new BudgetingService(_fx, TimeProvider.System).UpsertBudgetAsync(user, catId, 2026, 7, 120m);

        await using var db = _fx.CreateDbContext();
        (await db.Budgets.SingleAsync(b => b.UserId == user && b.Year == 2026 && b.Month == 7))
            .LimitMinor.Should().Be(12000);
        (await db.BudgetMonthLocks.SingleAsync(l => l.UserId == user)).LockedAt.Should().NotBeNull();
    }

    [Fact]
    public async Task Auto_lock_stamps_next_month_lazily_on_read()
    {
        var svc = NewService(new FixedTimeProvider(MidJune));
        var user = await SeedUserAsync();

        (await svc.GetNextMonthStatusAsync(user)).Locked.Should().BeFalse();

        await using (var db = _fx.CreateDbContext())
        {
            (await db.Users.SingleAsync(u => u.Id == user)).AutoLockNextMonthBudget = true;
            await db.SaveChangesAsync();
        }

        var status = await svc.GetNextMonthStatusAsync(user);
        status.AutoLockEnabled.Should().BeTrue();
        status.Locked.Should().BeTrue();
        status.LockedAuto.Should().BeTrue();
        await using var check = _fx.CreateDbContext();
        var row = await check.BudgetMonthLocks.SingleAsync(l => l.UserId == user);
        row.Month.Should().Be(7);
        row.LockedAuto.Should().BeTrue();
    }

    [Fact]
    public async Task Unlock_sticks_while_auto_lock_is_on()
    {
        var svc = NewService(new FixedTimeProvider(MidJune));
        var user = await SeedUserAsync();
        await using (var db = _fx.CreateDbContext())
        {
            (await db.Users.SingleAsync(u => u.Id == user)).AutoLockNextMonthBudget = true;
            await db.SaveChangesAsync();
        }
        (await svc.GetNextMonthStatusAsync(user)).Locked.Should().BeTrue();

        (await svc.LockNextMonthAsync(user, false)).Locked.Should().BeFalse();

        (await svc.GetNextMonthStatusAsync(user)).Locked.Should().BeFalse();
    }

    [Fact]
    public async Task Auto_lock_off_leaves_next_month_unlocked_on_read()
    {
        var svc = NewService(new FixedTimeProvider(MidJune));
        var user = await SeedUserAsync();

        (await svc.GetNextMonthStatusAsync(user)).Locked.Should().BeFalse();

        await using var db = _fx.CreateDbContext();
        (await db.BudgetMonthLocks.CountAsync(l => l.UserId == user)).Should().Be(0);
    }

    private async Task<string> SeedUserAsync()
    {
        await using var db = _fx.CreateDbContext();
        var tag = Guid.NewGuid().ToString("N");
        db.Users.Add(new AppUser { Id = tag, UserName = tag + "@e.com", Email = tag + "@e.com" });
        await db.SaveChangesAsync();
        return tag;
    }

    private async Task<int> SeedExpenseCategoryAsync(string user)
    {
        await using var db = _fx.CreateDbContext();
        var cat = new Category { UserId = user, Name = "Dining", Kind = CategoryKind.Expense, Group = BudgetGroup.Lifestyle };
        db.Categories.Add(cat);
        await db.SaveChangesAsync();
        return cat.Id;
    }
}
