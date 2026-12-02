using System.Reflection;
using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using MyBudget.Data;
using MyBudget.Features.Budgeting.Services;
using MyBudget.Features.Sharing.Services;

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
            BudgetingService budgeting, TransactionService transactions, IJointBudgetResolver jointResolver,
            BudgetLockService locks, CancellationToken ct) =>
        {
            var uid = UserId(principal);
            await using var db = await dbFactory.CreateDbContextAsync(ct);
            var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == uid, ct);
            if (user is null) return Results.Unauthorized();

            var owners = (await budgeting.GetViewableBudgetOwnersAsync(uid, ct))
                .Select(o => new BudgetOwnerResponse(o.OwnerUserId, o.Label, o.IsSelf, o.CanEdit))
                .ToList();
            // The shared budgets this user may log transactions into (Editor shares).
            var jointBudgets = owners.Where(o => !o.IsSelf && o.CanEdit).ToList();

            // While a joint budget is Active, joint state wins over the view/transaction defaults (both read
            // null) and auto-lock is the ledger's flag. The partner is named by DisplayName only, never email.
            var active = await jointResolver.GetEffectiveActiveAsync(uid, ct);
            string? defaultOwner, defaultTxOwner;
            bool autoLock;
            SettingsJoint? jointBlock = null;
            if (active is not null)
            {
                var ledgerIsMine = active.LedgerUserId == uid;
                var otherId = ledgerIsMine ? active.PartnerUserId : active.LedgerUserId;
                var otherName = await db.Users.AsNoTracking().Where(u => u.Id == otherId)
                    .Select(u => u.DisplayName).FirstOrDefaultAsync(ct);
                jointBlock = new SettingsJoint("Active", ledgerIsMine,
                    string.IsNullOrWhiteSpace(otherName) ? "Partner" : otherName.Trim());
                defaultOwner = null;
                defaultTxOwner = null;
                autoLock = (await locks.GetNextMonthStatusAsync(active.LedgerUserId, ct)).AutoLockEnabled;
            }
            else
            {
                defaultOwner = await budgeting.GetDefaultBudgetViewUserIdAsync(uid, ct);
                defaultTxOwner = await transactions.GetDefaultTransactionBudgetOwnerIdAsync(uid, ct);
                autoLock = user.AutoLockNextMonthBudget;
            }

            return Results.Ok(new SettingsState(
                user.DisplayName, user.Email, AppVersion,
                defaultOwner, owners, user.Theme, autoLock,
                defaultTxOwner, jointBudgets, jointBlock));
        });

        // Toggle auto-lock; the returned status stamps next month's Lock immediately when turned on. Joint
        // household: auto-lock is the ledger's flag, so an Active partner writes the ledger user's.
        settings.MapPost("/budget-autolock", async (SetAutoLockRequest req, ClaimsPrincipal principal,
            BudgetLockService locks, IJointBudgetResolver jointResolver, CancellationToken ct) =>
        {
            try
            {
                var ledger = await jointResolver.GetLedgerUserIdAsync(UserId(principal), ct);
                return Results.Ok(ToResponse(await locks.SetAutoLockAsync(ledger, req.Enabled, ct)));
            }
            catch (BudgetLockException ex)
            {
                return BadInput(ex.Message);
            }
        }).AddEndpointFilter<AntiforgeryFilter>();

        // The Budgets page's default owner. The service rejects (403) an owner the caller holds no share from;
        // null/empty/self = the caller's own budget.
        settings.MapPost("/default-budget-view", async (SetOwnerRequest req, ClaimsPrincipal principal,
            BudgetingService budgeting, CancellationToken ct) =>
        {
            var ownerId = string.IsNullOrEmpty(req.OwnerId) ? null : req.OwnerId;
            return await budgeting.SetDefaultBudgetViewUserIdAsync(UserId(principal), ownerId, ct)
                ? Results.NoContent() : NoBudgetAccess();
        }).AddEndpointFilter<AntiforgeryFilter>();

        // The budget new transactions default into. The service rejects (403) an owner the caller holds no
        // Editor share from.
        settings.MapPost("/default-transaction-budget", async (SetOwnerRequest req, ClaimsPrincipal principal,
            TransactionService transactions, CancellationToken ct) =>
        {
            var ownerId = string.IsNullOrEmpty(req.OwnerId) ? null : req.OwnerId;
            return await transactions.SetDefaultTransactionBudgetOwnerIdAsync(UserId(principal), ownerId, ct)
                ? Results.NoContent() : NoBudgetAccess();
        }).AddEndpointFilter<AntiforgeryFilter>();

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
}
