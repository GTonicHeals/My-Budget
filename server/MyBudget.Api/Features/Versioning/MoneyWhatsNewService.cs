using Microsoft.EntityFrameworkCore;
using MyBudget.Data;

namespace MyBudget.Features.Versioning;

/// <summary>
/// Once-per-minor launch card. Reads and stamps <see cref="AppUser.LastSeenMoneyVersion"/>. "Seen" compares
/// <c>major.minor</c> only, so 1.0 to 1.0.1 stays quiet and 1.0 to 1.1 shows again.
/// </summary>
public sealed class MoneyWhatsNewService(IDbContextFactory<AppDbContext> dbFactory)
{
    /// <summary>True when there is nothing to show (<paramref name="currentVersion"/> null) or the user's stamp is on the same major.minor.</summary>
    public async Task<bool> HasSeenAsync(string userId, string? currentVersion, CancellationToken ct = default)
    {
        if (currentVersion is null) return true;
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var stored = await db.Users
            .Where(u => u.Id == userId)
            .Select(u => u.LastSeenMoneyVersion)
            .FirstOrDefaultAsync(ct);
        return string.Equals(MinorOf(stored), MinorOf(currentVersion), StringComparison.OrdinalIgnoreCase);
    }

    public async Task MarkSeenAsync(string userId, string currentVersion, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        await db.Users
            .Where(u => u.Id == userId)
            .ExecuteUpdateAsync(s => s.SetProperty(u => u.LastSeenMoneyVersion, currentVersion), ct);
    }

    /// <summary>The <c>major.minor</c> part of a version ("v1.2.3" gives "1.2"), or null when blank.</summary>
    public static string? MinorOf(string? version)
    {
        if (string.IsNullOrWhiteSpace(version)) return null;
        var parts = version.Trim().TrimStart('v', 'V').Split('.');
        if (parts[0].Length == 0) return null;
        return parts.Length >= 2 ? parts[0] + "." + parts[1] : parts[0];
    }
}
