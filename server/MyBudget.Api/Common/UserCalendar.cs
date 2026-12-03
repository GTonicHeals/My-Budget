using Microsoft.EntityFrameworkCore;
using MyBudget.Data;

namespace MyBudget.Common;

/// <summary>
/// "Today" (and so "this month" and "next month") on a user's own calendar. Each user stores an IANA time
/// zone, synced from their browser (<see cref="Api.TimeZoneSyncFilter"/>); a missing or unknown zone means
/// UTC. A budget's calendar follows its owner: callers pass the budget owner's id (the ledger user in a joint
/// budget). See docs/adr/0002-month-boundaries-follow-the-users-time-zone.md.
/// </summary>
public static class UserCalendar
{
    /// <summary>Longest zone id accepted (the longest IANA id is about 30 characters).</summary>
    public const int MaxZoneIdLength = 64;

    // No zone is further ahead of UTC than +14.
    private static readonly TimeSpan EastmostOffset = TimeSpan.FromHours(14);

    /// <summary>Whether <paramref name="zoneId"/> names a time zone this server can resolve.</summary>
    public static bool IsKnownZone(string? zoneId) => Resolve(zoneId) is not null;

    /// <summary>The calendar date at <paramref name="utcNow"/> in <paramref name="zoneId"/> (UTC when missing or unknown).</summary>
    public static DateOnly Today(DateTimeOffset utcNow, string? zoneId)
    {
        var zone = Resolve(zoneId) ?? TimeZoneInfo.Utc;
        return DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(utcNow, zone).DateTime);
    }

    /// <summary>The calendar date for <paramref name="userId"/>, read from their stored zone.</summary>
    public static async Task<DateOnly> TodayAsync(
        AppDbContext db, TimeProvider clock, string userId, CancellationToken ct = default)
    {
        var zone = await db.Users.AsNoTracking()
            .Where(u => u.Id == userId).Select(u => u.TimeZone).FirstOrDefaultAsync(ct);
        return Today(clock.GetUtcNow(), zone);
    }

    /// <summary>The latest date it is anywhere on Earth: a bound for "due by today" pre-filters across users.</summary>
    public static DateOnly LatestToday(DateTimeOffset utcNow) =>
        DateOnly.FromDateTime(utcNow.ToOffset(EastmostOffset).DateTime);

    private static TimeZoneInfo? Resolve(string? zoneId)
    {
        if (string.IsNullOrWhiteSpace(zoneId) || zoneId.Length > MaxZoneIdLength)
            return null;
        return TimeZoneInfo.TryFindSystemTimeZoneById(zoneId, out var zone) ? zone : null;
    }
}
