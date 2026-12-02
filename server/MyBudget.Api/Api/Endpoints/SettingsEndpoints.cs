using System.Reflection;
using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using MyBudget.Data;
using MyBudget.Features.Budgeting;
using MyBudget.Features.Budgeting.Services;

namespace MyBudget.Api;

public static partial class ApiEndpoints
{
    private static readonly string AppVersion =
        (typeof(ApiEndpoints).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
         ?? "0.0.0").Split('+')[0];

    private static void MapSettings(RouteGroupBuilder api)
    {
        var settings = api.MapGroup("/settings");

        settings.MapGet("", async (ClaimsPrincipal principal, IDbContextFactory<AppDbContext> dbFactory,
            BudgetingService budgeting, CancellationToken ct) =>
        {
            var uid = UserId(principal);
            await using var db = await dbFactory.CreateDbContextAsync(ct);
            var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == uid, ct);
            if (user is null) return Results.Unauthorized();

            var owners = (await budgeting.GetViewableBudgetOwnersAsync(uid, ct))
                .Select(o => new BudgetOwnerResponse(o.OwnerUserId, o.Label, o.IsSelf, o.CanEdit))
                .ToList();
            return Results.Ok(new SettingsState(
                user.DisplayName, user.Email, AppVersion,
                user.DefaultBudgetViewUserId, owners, user.Theme, user.AutoLockNextMonthBudget,
                user.DefaultTransactionBudgetOwnerId, JointBudgets: null, Joint: null));
        });

        // Toggle auto-lock; the returned status stamps next month's Lock immediately when turned on.
        settings.MapPost("/budget-autolock", async (SetAutoLockRequest req, ClaimsPrincipal principal,
            IDbContextFactory<AppDbContext> dbFactory, BudgetLockService locks, CancellationToken ct) =>
        {
            var uid = UserId(principal);
            await using (var db = await dbFactory.CreateDbContextAsync(ct))
            {
                var user = await db.Users.FirstOrDefaultAsync(u => u.Id == uid, ct);
                if (user is null) return BadInput("We couldn't find your account.");
                user.AutoLockNextMonthBudget = req.Enabled;
                await db.SaveChangesAsync(ct);
            }
            return Results.Ok(ToResponse(await locks.GetNextMonthStatusAsync(uid, ct)));
        }).AddEndpointFilter<AntiforgeryFilter>();

        settings.MapPost("/default-budget-view", (SetOwnerRequest req, ClaimsPrincipal principal,
            IDbContextFactory<AppDbContext> dbFactory, CancellationToken ct) =>
            SetOwnerPreferenceAsync(req, principal, dbFactory, (u, v) => u.DefaultBudgetViewUserId = v, ct))
            .AddEndpointFilter<AntiforgeryFilter>();

        settings.MapPost("/default-transaction-budget", (SetOwnerRequest req, ClaimsPrincipal principal,
            IDbContextFactory<AppDbContext> dbFactory, CancellationToken ct) =>
            SetOwnerPreferenceAsync(req, principal, dbFactory, (u, v) => u.DefaultTransactionBudgetOwnerId = v, ct))
            .AddEndpointFilter<AntiforgeryFilter>();

        // Persist the appearance choice and mirror it to the pm-theme cookie the SPA shell and frontend read.
        settings.MapPost("/theme", async (SetThemeRequest req, ClaimsPrincipal principal, HttpContext http,
            IDbContextFactory<AppDbContext> dbFactory, CancellationToken ct) =>
        {
            if (ThemeChoiceExtensions.TryParse(req.Theme) is not { } theme)
                return BadInput("Theme is invalid.");
            await using var db = await dbFactory.CreateDbContextAsync(ct);
            var user = await db.Users.FirstOrDefaultAsync(u => u.Id == UserId(principal), ct);
            if (user is null) return BadInput("We couldn't find your account.");
            user.Theme = theme;
            await db.SaveChangesAsync(ct);
            ThemeChoiceExtensions.AppendThemeCookie(http.Response, theme, http.Request.IsHttps);
            return Results.NoContent();
        }).AddEndpointFilter<AntiforgeryFilter>();
    }

    // Only the caller's own budget is selectable in this slice; self is stored as null ("own budget").
    private static async Task<IResult> SetOwnerPreferenceAsync(SetOwnerRequest req, ClaimsPrincipal principal,
        IDbContextFactory<AppDbContext> dbFactory, Action<AppUser, string?> assign, CancellationToken ct)
    {
        var uid = UserId(principal);
        if (!BudgetAccess.IsOwnBudget(uid, req.OwnerId))
            return BudgetAccess.Forbidden();
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == uid, ct);
        if (user is null) return BadInput("We couldn't find your account.");
        assign(user, null);
        await db.SaveChangesAsync(ct);
        return Results.NoContent();
    }
}
