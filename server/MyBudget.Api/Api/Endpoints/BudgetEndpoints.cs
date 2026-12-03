using System.Security.Claims;
using MyBudget.Common;
using MyBudget.Features.Budgeting.Domain;
using MyBudget.Features.Budgeting.Dtos;
using MyBudget.Features.Budgeting.Services;
using MyBudget.Features.Sharing.Services;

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

    // Strict YYYY-MM (4-digit year, 2-digit month 1-12).
    private static bool TryParseYearMonth(string s, out YearMonth ym)
    {
        ym = default!;
        if (s.Length != 7 || s[4] != '-'
            || !int.TryParse(s.AsSpan(0, 4), System.Globalization.NumberStyles.None, null, out var y)
            || !int.TryParse(s.AsSpan(5, 2), System.Globalization.NumberStyles.None, null, out var m)
            || m is < 1 or > 12)
            return false;
        ym = new YearMonth(y, m);
        return true;
    }

    private static bool BadYearMonth(YearMonth? ym) =>
        ym is not null && (ym.Month is < 1 or > 12 || ym.Year is < 1900 or > 9000);

    private static NextMonthLockResponse ToResponse(NextMonthLockStatus s) =>
        new(s.Year, s.Month, s.MonthLabel, s.Locked, s.AutoLockEnabled);

    private static void MapBudget(RouteGroupBuilder api)
    {
        var budget = api.MapGroup("/budget");

        // The Dashboard's month: per-category Cap vs spend, income, left-to-spend, net.
        // Viewer-aware: ownerId names whose month to read (default: the caller's ledger); the owner or any share
        // member may read, anyone else gets 403.
        budget.MapGet("/month", async (int year, int month, string? ownerId, ClaimsPrincipal user,
            BudgetMonthService months, TransactionService transactions, IJointBudgetResolver joint, CancellationToken ct) =>
        {
            if (ValidateYearMonth(year, month) is { } bad)
                return bad;
            var uid = UserId(user);
            var (_, owner) = await ResolveOwnerAsync(joint, uid, ownerId, ct);
            if (await transactions.GetLedgerAccessAsync(uid, owner, ct) == LedgerAccess.None)
                return NoBudgetAccess();
            return Results.Ok(await months.GetMonthForViewerAsync(uid, owner, year, month, ct));
        });

        // The next month's Lock state (server-authoritative, in the ledger owner's time zone; auto-lock stamps lazily here). Joint
        // household: the Lock is the ledger's, so an Active partner reads (and sets) the ledger's state.
        budget.MapGet("/lock", async (ClaimsPrincipal user, BudgetLockService locks, IJointBudgetResolver joint,
            CancellationToken ct) =>
            Results.Ok(ToResponse(await locks.GetNextMonthStatusAsync(await joint.GetLedgerUserIdAsync(UserId(user), ct), ct))));

        // Lock / unlock the next month. The month is computed server-side; the body carries only the flag.
        budget.MapPost("/lock", async (LockNextMonthRequest req, ClaimsPrincipal user,
            BudgetLockService locks, IJointBudgetResolver joint, CancellationToken ct) =>
        {
            try
            {
                var uid = UserId(user);
                var ledger = await joint.GetLedgerUserIdAsync(uid, ct);
                return Results.Ok(ToResponse(await locks.LockNextMonthAsync(ledger, req.Lock, uid, ct)));
            }
            catch (BudgetLockException ex)
            {
                return BadInput(ex.Message);
            }
        }).AddEndpointFilter<AntiforgeryFilter>();

        // Next occurrence of each active recurring expense within the window (default 45 days, clamped to 1-366).
        budget.MapGet("/upcoming-bills", async (int? days, ClaimsPrincipal user,
            RecurringTransactionService recurring, IJointBudgetResolver joint, CancellationToken ct) =>
        {
            // Joint household: schedules live in the ledger.
            var ledger = await joint.GetLedgerUserIdAsync(UserId(user), ct);
            // Materialise anything due first so a bill due yesterday isn't missing from the list.
            await recurring.TryGenerateDueForUserAsync(ledger, ct);
            return Results.Ok(await recurring.GetUpcomingBillsAsync(ledger, Math.Clamp(days ?? 45, 1, 366), ct));
        });

        // Spend-vs-Cap for one month (expense rows only). Viewer-aware like /month; CanEdit says whether the
        // caller may write to that budget (the owner, or an Editor/Owner share).
        budget.MapGet("/report", async (int year, int month, string? ownerId, ClaimsPrincipal user,
            BudgetingService budgeting, TransactionService transactions, IJointBudgetResolver joint, CancellationToken ct) =>
        {
            if (ValidateYearMonth(year, month) is { } bad)
                return bad;
            var uid = UserId(user);
            var (_, owner) = await ResolveOwnerAsync(joint, uid, ownerId, ct);
            var access = await transactions.GetLedgerAccessAsync(uid, owner, ct);
            if (access == LedgerAccess.None)
                return NoBudgetAccess();

            var rows = (await budgeting.GetMonthlyReportForOwnerAsync(uid, owner, year, month, ct))
                .Where(r => r.Kind == CategoryKind.Expense)
                .Select(r => new BudgetReportRow(
                    r.CategoryId, r.CategoryName, r.ColorHex, r.SpentMinor,
                    r.TemplateLimitMinor, r.LimitMinor, r.CarryOverMinor, r.CarryOverEnabled,
                    r.DefaultBudgetMinor, r.IsFromDefault,
                    r.ShowWeekly, r.WeekSpentMinor, r.PerWeekMinor, r.WeekAllowanceMinor, r.AheadOfPace,
                    r.WeekStartLeftMinor, r.WeekStartDaysLeft))
                .ToList();
            return Results.Ok(new BudgetReport(year, month, CanEdit: access == LedgerAccess.Edit, rows));
        });

        // Set/clear one category's monthly Cap. The service gates the write (the owner, or an Editor/Owner
        // share; false = 403) and ignores a category the owner doesn't own.
        budget.MapPost("/cap", async (SetCapRequest req, ClaimsPrincipal user,
            BudgetingService budgeting, IJointBudgetResolver joint, CancellationToken ct) =>
        {
            if (ValidateYearMonth(req.Year, req.Month) is { } bad)
                return bad;
            if (req.Limit < 0)
                return BadInput("Budget can't be negative.");
            if (!Money.TryToMinor(req.Limit, out _, out var error))
                return BadInput(error);
            var uid = UserId(user);
            var (_, owner) = await ResolveOwnerAsync(joint, uid, req.OwnerId, ct);
            var ok = await budgeting.UpsertBudgetForOwnerAsync(
                uid, owner, req.CategoryId, req.Year, req.Month, req.Limit, req.EnableCarryOver, ct);
            return ok ? Results.NoContent() : NoBudgetAccess();
        }).AddEndpointFilter<AntiforgeryFilter>();

        // Fill a month from the previous one; never overwrites a Cap already set.
        budget.MapPost("/copy-previous", async (CopyPreviousBudgetsRequest req, ClaimsPrincipal user,
            BudgetingService budgeting, IJointBudgetResolver joint, CancellationToken ct) =>
        {
            if (ValidateYearMonth(req.Year, req.Month) is { } bad)
                return bad;
            var uid = UserId(user);
            var (_, owner) = await ResolveOwnerAsync(joint, uid, req.OwnerId, ct);
            var copied = await budgeting.CopyPreviousMonthForOwnerAsync(uid, owner, req.Year, req.Month, ct);
            return copied is null ? NoBudgetAccess() : Results.Ok(new CopyPreviousBudgetsResponse(copied.Value));
        }).AddEndpointFilter<AntiforgeryFilter>();

        // Set/clear a category's Default cap (applies to every month without its own Cap).
        budget.MapPost("/default", async (SetDefaultRequest req, ClaimsPrincipal user,
            BudgetingService budgeting, IJointBudgetResolver joint, CancellationToken ct) =>
        {
            if (req.Amount < 0)
                return BadInput("Default can't be negative.");
            if (!Money.TryToMinor(req.Amount, out _, out var error))
                return BadInput(error);
            var uid = UserId(user);
            var (_, owner) = await ResolveOwnerAsync(joint, uid, req.OwnerId, ct);
            var ok = await budgeting.SetCategoryDefaultForOwnerAsync(
                uid, owner, req.CategoryId, req.Amount, req.EnableCarryOver, ct);
            return ok ? Results.NoContent() : NoBudgetAccess();
        }).AddEndpointFilter<AntiforgeryFilter>();

        // Carry-over history picker data: recent months of one category plus the saved plan, if any.
        // Reads: the owner or any share member (otherwise 403); a category that isn't the owner's is a 404.
        budget.MapGet("/carry-history", async (int categoryId, int year, int month, string? ownerId, string? before,
            ClaimsPrincipal user, CarryOverPlanService plans, TransactionService transactions,
            IJointBudgetResolver joint, CancellationToken ct) =>
        {
            if (ValidateYearMonth(year, month) is { } bad)
                return bad;
            YearMonth? beforeMonth = null;
            if (!string.IsNullOrEmpty(before))
            {
                if (!TryParseYearMonth(before, out var parsed))
                    return BadInput("before must be YYYY-MM.");
                beforeMonth = parsed;
            }
            var uid = UserId(user);
            var (_, owner) = await ResolveOwnerAsync(joint, uid, ownerId, ct);
            if (await transactions.GetLedgerAccessAsync(uid, owner, ct) == LedgerAccess.None)
                return NoBudgetAccess();
            var history = await plans.GetHistoryForOwnerAsync(uid, owner, categoryId, year, month, beforeMonth, ct);
            return history is null ? Results.NotFound() : Results.Ok(history);
        });

        // Save a category's Carry-over plan for a month. Writes: the owner or an Editor/Owner share (false =
        // 403); a CarryPlanException (incl. a category the owner doesn't have) is a validation failure (400).
        budget.MapPost("/carry-plan", async (SaveCarryPlanRequest req, ClaimsPrincipal user,
            CarryOverPlanService plans, IJointBudgetResolver joint, CancellationToken ct) =>
        {
            if (ValidateYearMonth(req.Year, req.Month) is { } bad)
                return bad;
            if (req.Months is null)
                return BadInput("Months is required.");
            if (!Enum.IsDefined(req.Mode))
                return BadInput("Mode is invalid.");
            if (req.Limit < 0)
                return BadInput("Budget can't be negative.");
            if (!Money.TryToMinor(req.Limit, out _, out var error))
                return BadInput(error);
            if (BadYearMonth(req.RangeFrom) || BadYearMonth(req.RangeTo))
                return BadInput("Range month is out of range.");
            foreach (var pick in req.Months)
            {
                if (pick is null || BadYearMonth(new YearMonth(pick.Year, pick.Month)))
                    return BadInput("Month pick is out of range.");
                if (!Enum.IsDefined(pick.Treatment))
                    return BadInput("Month treatment is invalid.");
            }
            try
            {
                var uid = UserId(user);
                var (_, owner) = await ResolveOwnerAsync(joint, uid, req.OwnerId, ct);
                var ok = await plans.SaveForOwnerAsync(uid, owner, new SaveCarryPlan(
                    req.CategoryId, req.Year, req.Month, req.Mode, req.RangeFrom, req.RangeTo,
                    req.Months, req.Limit, req.KeepStart), ct);
                return ok ? Results.NoContent() : NoBudgetAccess();
            }
            catch (CarryPlanException ex)
            {
                return BadInput(ex.Message);
            }
        }).AddEndpointFilter<AntiforgeryFilter>();
    }
}
