using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using MyBudget.Common;
using MyBudget.Data;

namespace MyBudget.Api;

/// <summary>
/// Keeps each user's stored time zone in step with their browser. The SPA sends its IANA zone in the
/// <c>X-Time-Zone</c> header on every API call; when it names a known zone that differs from the stored
/// one, it is saved before the endpoint runs, so this request already uses it (and so does the background
/// recurring pass, which has no request to read it from). A missing or unknown header changes nothing.
/// A short-lived cache spares the database a read on every call.
/// <para>Writing on a GET is safe here: a cross-site page can't set a custom header without a CORS
/// preflight, which this API never grants.</para>
/// </summary>
internal sealed class TimeZoneSyncFilter(IMemoryCache cache, IDbContextFactory<AppDbContext> dbFactory) : IEndpointFilter
{
    public const string HeaderName = "X-Time-Zone";
    private static readonly TimeSpan CacheFor = TimeSpan.FromMinutes(30);

    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var http = context.HttpContext;
        var userId = http.User.FindFirstValue(ClaimTypes.NameIdentifier);
        var zone = http.Request.Headers[HeaderName].ToString();
        if (userId is not null && UserCalendar.IsKnownZone(zone))
            await SyncAsync(userId, zone, http.RequestAborted);

        return await next(context);
    }

    private async Task SyncAsync(string userId, string zone, CancellationToken ct)
    {
        var key = (nameof(TimeZoneSyncFilter), userId);
        if (cache.TryGetValue(key, out string? known) && known == zone)
            return;

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        await db.Users.Where(u => u.Id == userId && (u.TimeZone == null || u.TimeZone != zone))
            .ExecuteUpdateAsync(s => s.SetProperty(u => u.TimeZone, zone), ct);
        cache.Set(key, zone, CacheFor);
    }
}
