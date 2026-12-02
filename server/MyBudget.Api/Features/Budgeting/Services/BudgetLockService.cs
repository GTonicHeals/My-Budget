using System.Globalization;
using Microsoft.EntityFrameworkCore;
using MyBudget.Data;
using MyBudget.Features.Budgeting.Domain;
using MyBudget.Features.Budgeting.Dtos;

namespace MyBudget.Features.Budgeting.Services;

/// <summary>
/// The Lock marker: "next month's Caps are planned". Locking never freezes the plan (the budget stays
/// editable) and has no side effects beyond the <see cref="BudgetMonthLock"/> row. With the auto-lock
/// preference on, reading the status stamps the Lock lazily (there is no background worker).
/// <para>"Next month" is server-authoritative: always first-of-this-month + 1 in UTC, never supplied by
/// the client.</para>
/// </summary>
public sealed class BudgetLockService(IDbContextFactory<AppDbContext> dbFactory, TimeProvider clock)
{
    /// <summary>The (year, month) of the upcoming month, server-authoritative in UTC.</summary>
    public (int Year, int Month) NextMonth(DateTimeOffset now)
    {
        var firstOfNext = new DateTime(now.Year, now.Month, 1, 0, 0, 0, DateTimeKind.Utc).AddMonths(1);
        return (firstOfNext.Year, firstOfNext.Month);
    }

    /// <summary>
    /// The upcoming month's Lock state. When the user's auto-lock preference is on and the month isn't
    /// locked yet, it is stamped here (LockedAuto = true).
    /// </summary>
    public async Task<NextMonthLockStatus> GetNextMonthStatusAsync(string userId, CancellationToken ct = default)
    {
        var now = clock.GetUtcNow();
        var (y, m) = NextMonth(now);
        await using var db = await dbFactory.CreateDbContextAsync(ct);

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
            else if (row.LockedAt is null)
            {
                row.LockedAt = now;
                row.LockedAuto = true;
                await db.SaveChangesAsync(ct);
            }
        }

        return await BuildStatusAsync(db, userId, y, m, autoLock, ct);
    }

    /// <summary>
    /// Lock (or unlock) the upcoming month. No precondition: locking is allowed with nothing assigned.
    /// A manual Lock clears the auto flag; unlock keeps the row but nulls the stamp.
    /// </summary>
    public async Task<NextMonthLockStatus> LockNextMonthAsync(
        string userId, bool lockIt, CancellationToken ct = default)
    {
        var now = clock.GetUtcNow();
        var (y, m) = NextMonth(now);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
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
        }
        else if (row is not null)
        {
            row.LockedAt = null;
            row.LockedAuto = false;
        }

        await db.SaveChangesAsync(ct);
        return await BuildStatusAsync(db, userId, y, m, autoLock, ct);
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
