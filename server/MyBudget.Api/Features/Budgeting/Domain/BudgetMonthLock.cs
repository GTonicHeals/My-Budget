using MyBudget.Data;

namespace MyBudget.Features.Budgeting.Domain;

/// <summary>
/// A user's Lock on a target month's budget: a deliberate "I've planned this month" marker (or stamped
/// automatically when <see cref="AppUser.AutoLockNextMonthBudget"/> is on). Locking does not freeze the
/// plan. One row per <c>(UserId, Year, Month)</c>, where Year/Month are the target month.
/// </summary>
public sealed class BudgetMonthLock
{
    public int Id { get; set; }

    public string UserId { get; set; } = default!;

    /// <summary>The target month being locked.</summary>
    public int Year { get; set; }

    /// <summary>The target month being locked (1-12).</summary>
    public int Month { get; set; }

    /// <summary>When the user locked this month; null = not locked (unlock clears this, keeping the row).</summary>
    public DateTimeOffset? LockedAt { get; set; }

    /// <summary>True when the lock was stamped by the auto-lock preference rather than a manual click.</summary>
    public bool LockedAuto { get; set; }

    /// <summary>Who locked it; null = <see cref="UserId"/>. Set null on user delete.</summary>
    public string? LockedByUserId { get; set; }

    public AppUser User { get; set; } = default!;
}
