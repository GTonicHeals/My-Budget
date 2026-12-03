using Microsoft.EntityFrameworkCore;
using MyBudget.Common;
using MyBudget.Data;

namespace MyBudget.Features.Sharing.Services;

public sealed record NotificationItem(int Id, Domain.BudgetNotificationKind Kind, string Text, DateTimeOffset CreatedAt, bool Read);

public sealed record NotificationFeed(int Unread, IReadOnlyList<NotificationItem> Items);

/// <summary>Reads and marks the caller's own joint budget notifications. Always recipient-scoped.</summary>
public sealed class BudgetNotificationService(IDbContextFactory<AppDbContext> dbFactory, TimeProvider clock)
{
    public const int MaxTake = 100;

    public async Task<NotificationFeed> GetAsync(string recipientUserId, int take, CancellationToken ct = default)
    {
        take = Math.Clamp(take, 1, MaxTake);
        await using var db = await dbFactory.CreateDbContextAsync(ct);

        var unread = await db.BudgetNotifications.AsNoTracking()
            .CountAsync(n => n.RecipientUserId == recipientUserId && n.ReadAt == null, ct);
        // SQLite cannot ORDER BY DateTimeOffset: take a bounded recent window by Id, then order by CreatedAt
        // in memory (a coalesced row keeps its Id but gets a fresh CreatedAt).
        var window = await db.BudgetNotifications.AsNoTracking()
            .Where(n => n.RecipientUserId == recipientUserId)
            .OrderByDescending(n => n.Id)
            .Take(Math.Max(take, 200)).ToListAsync(ct);
        var rows = window.OrderByDescending(n => n.CreatedAt).ThenByDescending(n => n.Id).Take(take).ToList();

        var actorIds = rows.Where(r => r.ActorUserId != null).Select(r => r.ActorUserId!).Distinct().ToList();
        var names = actorIds.Count == 0
            ? new Dictionary<string, string?>()
            : await db.Users.AsNoTracking().Where(u => actorIds.Contains(u.Id))
                .ToDictionaryAsync(u => u.Id, u => u.DisplayName, ct);

        var renamedIds = rows.Where(r => r.Kind == Domain.BudgetNotificationKind.CategoryRenamed && r.CategoryId != null)
            .Select(r => r.CategoryId!.Value).Distinct().ToList();
        var current = renamedIds.Count == 0
            ? new Dictionary<int, string>()
            : await db.Categories.AsNoTracking().Where(c => renamedIds.Contains(c.Id))
                .ToDictionaryAsync(c => c.Id, c => c.Name, ct);

        var today = await UserCalendar.TodayAsync(db, clock, recipientUserId, ct);
        var items = rows.Select(r =>
        {
            // Never the email: a partner with no display name is just "Partner".
            string actor = r.ActorUserId is null ? "Your partner"
                : (names.TryGetValue(r.ActorUserId, out var dn) && !string.IsNullOrWhiteSpace(dn) ? dn : "Partner");
            string? cur = r.CategoryId is { } cid && current.TryGetValue(cid, out var cn) ? cn : null;
            return new NotificationItem(r.Id, r.Kind, BudgetNotificationText.Build(r, actor, cur, today), r.CreatedAt, r.ReadAt != null);
        }).ToList();

        return new NotificationFeed(unread, items);
    }

    /// <summary>Marks the caller's unread notifications read (<paramref name="ids"/> null = all). Ids owned by
    /// someone else are ignored. Returns how many were marked.</summary>
    public async Task<int> MarkReadAsync(string recipientUserId, IReadOnlyList<int>? ids, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var q = db.BudgetNotifications.Where(n => n.RecipientUserId == recipientUserId && n.ReadAt == null);
        if (ids is not null) q = q.Where(n => ids.Contains(n.Id));
        var now = clock.GetUtcNow();
        var rows = await q.ToListAsync(ct);
        foreach (var r in rows) r.ReadAt = now;
        await db.SaveChangesAsync(ct);
        return rows.Count;
    }
}
