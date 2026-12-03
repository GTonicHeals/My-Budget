using System.Globalization;
using Microsoft.EntityFrameworkCore;
using MyBudget.Common;
using MyBudget.Data;
using MyBudget.Features.Budgeting.Domain;
using MyBudget.Features.Budgeting.Dtos;

namespace MyBudget.Features.Budgeting.Services;

/// <summary>
/// The Lock marker: "next month's Caps are planned". Locking never freezes the plan (the budget stays
/// editable) and has no side effects beyond the <see cref="BudgetMonthLock"/> row. With the auto-lock
/// preference on, reading the status stamps the Lock lazily (there is no background worker).
/// <para>"Next month" is server-authoritative: the month after the budget owner's today in their time zone
/// (<see cref="UserCalendar"/>), never supplied by the client.</para>
/// </summary>
public sealed class BudgetLockService(IDbContextFactory<AppDbContext> dbFactory, TimeProvider clock)
{
    /// <summary>The (year, month) after the one <paramref name="today"/> falls in.</summary>
    public static (int Year, int Month) NextMonth(DateOnly today)
    {
        var firstOfNext = new DateOnly(today.Year, today.Month, 1).AddMonths(1);
        return (firstOfNext.Year, firstOfNext.Month);
    }

    /// <summary>
    /// The upcoming month's Lock state. When the user's auto-lock preference is on and the month has
    /// no row yet, it is stamped here (LockedAuto = true).
    /// </summary>
    public async Task<NextMonthLockStatus> GetNextMonthStatusAsync(string userId, CancellationToken ct = default)
    {
        var now = clock.GetUtcNow();
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var (y, m) = NextMonth(await UserCalendar.TodayAsync(db, clock, userId, ct));

        var autoLock = await db.Users.AsNoTracking()
            .Where(u => u.Id == userId).Select(u => u.AutoLockNextMonthBudget).FirstOrDefaultAsync(ct);
        if (autoLock)
        {
            var row = await db.BudgetMonthLocks
                .FirstOrDefaultAsync(l => l.UserId == userId && l.Year == y && l.Month == m, ct);
            if (row is null)
            {
                db.BudgetMonthLocks.Add(new BudgetMonthLock
                {
                    UserId = userId, Year = y, Month = m, LockedAt = now, LockedAuto = true,
                });
                await db.SaveChangesAsync(ct);
            }
            // An existing row with no stamp means the user unlocked it: leave it unlocked.
        }

        return await BuildStatusAsync(db, userId, y, m, autoLock, ct);
    }

    /// <summary>
    /// Lock (or unlock) the upcoming month. No precondition: locking is allowed with nothing assigned.
    /// A manual Lock clears the auto flag; unlock keeps the row but nulls the stamp. <paramref name="userId"/>
    /// is the ledger user; <paramref name="actorUserId"/> is who pressed the button (a joint partner), recorded
    /// as <see cref="BudgetMonthLock.LockedByUserId"/> only when it isn't the ledger user.
    /// </summary>
    public async Task<NextMonthLockStatus> LockNextMonthAsync(
        string userId, bool lockIt, string? actorUserId = null, CancellationToken ct = default)
    {
        var now = clock.GetUtcNow();
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var (y, m) = NextMonth(await UserCalendar.TodayAsync(db, clock, userId, ct));
        var autoLock = await db.Users.AsNoTracking()
            .Where(u => u.Id == userId).Select(u => (bool?)u.AutoLockNextMonthBudget).FirstOrDefaultAsync(ct)
            ?? throw new BudgetLockException("We couldn't find your account.");

        var row = await db.BudgetMonthLocks
            .FirstOrDefaultAsync(l => l.UserId == userId && l.Year == y && l.Month == m, ct);
        if (lockIt)
        {
            if (row is null)
            {
                row = new BudgetMonthLock { UserId = userId, Year = y, Month = m };
                db.BudgetMonthLocks.Add(row);
            }
            row.LockedAt = now;
            row.LockedAuto = false;
            row.LockedByUserId = actorUserId is null || actorUserId == userId ? null : actorUserId;
        }
        else if (row is not null)
        {
            row.LockedAt = null;
            row.LockedAuto = false;
            row.LockedByUserId = null;
        }

        await db.SaveChangesAsync(ct);
        return await BuildStatusAsync(db, userId, y, m, autoLock, ct);
    }

    /// <summary>
    /// Sets the auto-lock preference of <paramref name="userId"/> (the ledger user, for a joint partner) and
    /// returns the upcoming month's state; turning it on stamps the Lock immediately.
    /// </summary>
    public async Task<NextMonthLockStatus> SetAutoLockAsync(string userId, bool enabled, CancellationToken ct = default)
    {
        await using (var db = await dbFactory.CreateDbContextAsync(ct))
        {
            var user = await db.Users.FirstOrDefaultAsync(u => u.Id == userId, ct)
                ?? throw new BudgetLockException("We couldn't find your account.");
            user.AutoLockNextMonthBudget = enabled;
            await db.SaveChangesAsync(ct);
        }
        return await GetNextMonthStatusAsync(userId, ct);
    }

    private static async Task<NextMonthLockStatus> BuildStatusAsync(
        AppDbContext db, string userId, int year, int month, bool autoLock, CancellationToken ct)
    {
        var row = await db.BudgetMonthLocks.AsNoTracking()
            .FirstOrDefaultAsync(l => l.UserId == userId && l.Year == year && l.Month == month, ct);
        var locked = row?.LockedAt != null;
        var label = new DateOnly(year, month, 1).ToString("MMMM yyyy", CultureInfo.InvariantCulture);
        return new NextMonthLockStatus(year, month, label, locked, locked && row!.LockedAuto, autoLock);
    }
}
