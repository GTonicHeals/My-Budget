using System.Security.Claims;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.EntityFrameworkCore;
using MyBudget.Common;
using MyBudget.Data;

namespace MyBudget.Api;

/// <summary>
/// The JSON API behind the SPA. Every endpoint sits behind the Identity cookie
/// (<c>RequireAuthorization</c>: 401/403, never a login redirect) and derives the user id from the
/// authenticated principal, never from the request. Mutations additionally validate antiforgery
/// via <see cref="AntiforgeryFilter"/>. Feature areas are mapped one <c>Map&lt;Area&gt;</c> call each.
/// </summary>
public static partial class ApiEndpoints
{
    public static void MapApi(this WebApplication app)
    {
        var api = app.MapGroup("/api").RequireAuthorization();
        // Saves the browser's time zone (X-Time-Zone) on the user before any endpoint works out a date.
        api.AddEndpointFilter<TimeZoneSyncFilter>();

        // Hands the SPA a request token (and sets the antiforgery cookie); it echoes the token in the
        // X-CSRF-TOKEN header on every mutation. Safe GET, no state change.
        api.MapGet("/antiforgery/token", (HttpContext http, IAntiforgery antiforgery) =>
        {
            var tokens = antiforgery.GetAndStoreTokens(http);
            return Results.Ok(new { token = tokens.RequestToken });
        });

        MapCategories(api);
        MapTransactions(api);
        MapBudget(api);
        MapRecurring(api);
        MapSavings(api);
        MapDebts(api);
        MapAccounts(api);
        MapSettings(api);
        MapFamily(api);
        MapNotifications(api);
        MapReports(api);
        MapVault(api);
        MapChangelog(api);
        MapBugReports(api);
    }

    /// <summary>Today on <paramref name="userId"/>'s calendar (their stored time zone; see <see cref="UserCalendar"/>).</summary>
    internal static async Task<DateOnly> TodayForAsync(
        IDbContextFactory<AppDbContext> dbFactory, TimeProvider clock, string userId, CancellationToken ct)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await UserCalendar.TodayAsync(db, clock, userId, ct);
    }

    /// <summary>The caller's user id, from the authenticated principal.</summary>
    internal static string UserId(ClaimsPrincipal user) =>
        user.FindFirstValue(ClaimTypes.NameIdentifier)
        ?? throw new InvalidOperationException("Authenticated principal has no NameIdentifier claim.");
}
