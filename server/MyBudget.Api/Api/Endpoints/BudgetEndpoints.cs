using System.Security.Claims;
using MyBudget.Common;
using MyBudget.Features.Budgeting;
using MyBudget.Features.Budgeting.Domain;
using MyBudget.Features.Budgeting.Services;

namespace MyBudget.Api;

public static partial class ApiEndpoints
{
    private static IResult BadInput(string detail) =>
        Results.Problem(detail: detail, statusCode: StatusCodes.Status400BadRequest);

    // Shared year/month validation; returns a 400 or null when fine.
    private static IResult? ValidateYearMonth(int year, int month) =>
        month is < 1 or > 12 ? BadInput("Month must be 1–12.")
        : year is < 1900 or > 9000 ? BadInput("Year is out of range.")
        : null;

    private static void MapBudget(RouteGroupBuilder api)
    {
        var budget = api.MapGroup("/budget");

        // The Dashboard's month: per-category Cap vs spend, income, left-to-spend, net.
        budget.MapGet("/month", async (int year, int month, string? ownerId, ClaimsPrincipal user,
            BudgetMonthService months, CancellationToken ct) =>
        {
            if (ValidateYearMonth(year, month) is { } bad)
                return bad;
            var uid = UserId(user);
            if (!BudgetAccess.IsOwnBudget(uid, ownerId))
                return BudgetAccess.Forbidden();
            return Results.Ok(await months.GetMonthAsync(uid, year, month, ct));
        });

        // Recurring transactions arrive in a later slice, so there are never any upcoming bills yet.
        budget.MapGet("/upcoming-bills", (int? days) => Results.Ok(Array.Empty<object>()));

        // Spend-vs-Cap for one month (expense rows only).
        budget.MapGet("/report", async (int year, int month, string? ownerId, ClaimsPrincipal user,
            BudgetingService budgeting, CancellationToken ct) =>
        {
            if (ValidateYearMonth(year, month) is { } bad)
                return bad;
            var uid = UserId(user);
            if (!BudgetAccess.IsOwnBudget(uid, ownerId))
                return BudgetAccess.Forbidden();

            var rows = (await budgeting.GetMonthlyReportAsync(uid, year, month, ct))
                .Where(r => r.Kind == CategoryKind.Expense)
                .Select(r => new BudgetReportRow(
                    r.CategoryId, r.CategoryName, r.ColorHex, r.SpentMinor,
                    r.TemplateLimitMinor, r.LimitMinor, r.CarryOverMinor, r.CarryOverEnabled,
                    r.DefaultBudgetMinor, r.IsFromDefault,
                    r.ShowWeekly, r.WeekSpentMinor, r.PerWeekMinor, r.WeekAllowanceMinor, r.AheadOfPace,
                    r.WeekStartLeftMinor, r.WeekStartDaysLeft))
                .ToList();
            return Results.Ok(new BudgetReport(year, month, CanEdit: true, rows));
        });

        // Set/clear one category's monthly Cap. A category the caller doesn't own is ignored.
        budget.MapPost("/cap", async (SetCapRequest req, ClaimsPrincipal user,
            BudgetingService budgeting, CancellationToken ct) =>
        {
            if (ValidateYearMonth(req.Year, req.Month) is { } bad)
                return bad;
            var uid = UserId(user);
            if (!BudgetAccess.IsOwnBudget(uid, req.OwnerId))
                return BudgetAccess.Forbidden();
            if (req.Limit < 0)
                return BadInput("Budget can't be negative.");
            if (!Money.TryToMinor(req.Limit, out _, out var error))
                return BadInput(error);
            await budgeting.UpsertBudgetAsync(uid, req.CategoryId, req.Year, req.Month, req.Limit, req.EnableCarryOver, ct);
            return Results.NoContent();
        }).AddEndpointFilter<AntiforgeryFilter>();

        // Fill a month from the previous one; never overwrites a Cap already set.
        budget.MapPost("/copy-previous", async (CopyPreviousBudgetsRequest req, ClaimsPrincipal user,
            BudgetingService budgeting, CancellationToken ct) =>
        {
            if (ValidateYearMonth(req.Year, req.Month) is { } bad)
                return bad;
            var uid = UserId(user);
            if (!BudgetAccess.IsOwnBudget(uid, req.OwnerId))
                return BudgetAccess.Forbidden();
            var copied = await budgeting.CopyPreviousMonthAsync(uid, req.Year, req.Month, ct);
            return Results.Ok(new CopyPreviousBudgetsResponse(copied));
        }).AddEndpointFilter<AntiforgeryFilter>();

        // Set/clear a category's Default cap (applies to every month without its own Cap).
        budget.MapPost("/default", async (SetDefaultRequest req, ClaimsPrincipal user,
            BudgetingService budgeting, CancellationToken ct) =>
        {
            var uid = UserId(user);
            if (!BudgetAccess.IsOwnBudget(uid, req.OwnerId))
                return BudgetAccess.Forbidden();
            if (req.Amount < 0)
                return BadInput("Default can't be negative.");
            if (!Money.TryToMinor(req.Amount, out _, out var error))
                return BadInput(error);
            await budgeting.SetCategoryDefaultAsync(uid, req.CategoryId, req.Amount, req.EnableCarryOver, ct);
            return Results.NoContent();
        }).AddEndpointFilter<AntiforgeryFilter>();
    }
}
