using System.Security.Claims;
using MyBudget.Features.Debts.Dtos;
using MyBudget.Features.Debts.Services;

namespace MyBudget.Api;

public static partial class ApiEndpoints
{
    private static DebtResponse ToResponse(DebtSummary d) =>
        new(d.Debt.Id, d.Debt.Name, d.BalanceMinor, d.OriginalMinor, d.PaidOffMinor, d.Progress, d.IsPaidOff,
            d.Milestone.ToString(), d.EstimatedPayoffDate, d.IsOwned, d.Debt.IsArchived, d.Debt.Currency);

    // Shared by create and update; returns a 400 or null when fine.
    private static IResult? ValidateDebt(SaveDebtRequest req)
    {
        if (string.IsNullOrWhiteSpace(req.Name))
            return BadInput("Give the debt a name.");
        if (req.OriginalPrincipal <= 0)
            return BadInput("Enter the original amount owed.");
        if (!TryMinor(req.OriginalPrincipal, out var rejected))
            return rejected;
        if (req.CurrentBalance is { } balance && !TryMinor(balance, out rejected))
            return rejected;
        return null;
    }

    private static void MapDebts(RouteGroupBuilder api)
    {
        // Every writer reads and writes a debt row whose balance is a concurrency token, so any of them can lose a
        // race with a payment. One group filter turns that into a 409 for all of them.
        var debts = api.MapGroup("/debts").AddEndpointFilter<BalanceConflictFilter>();

        // The whole page in one read.
        debts.MapGet("", async (ClaimsPrincipal user, DebtService svc, CancellationToken ct) =>
        {
            var uid = UserId(user);
            var active = await svc.GetDebtsAsync(uid, ct);
            var archived = await svc.GetArchivedDebtsAsync(uid, ct);
            // Debts shared with the caller are listed apart from their own, which keeps them out of the
            // "total owed (yours)" figure. Archived shared debts stay with their owner's list.
            return Results.Ok(new DebtStateResponse(
                active.Where(d => d.IsOwned).Select(ToResponse).ToList(),
                active.Where(d => !d.IsOwned).Select(ToResponse).ToList(),
                archived.Where(d => d.IsOwned).Select(ToResponse).ToList()));
        });

        // A debt's payment history, newest first, for its owner or a member. Anyone else gets 404.
        debts.MapGet("/{id:int}/payments", async (int id, ClaimsPrincipal user, DebtService svc, CancellationToken ct) =>
        {
            var uid = UserId(user);
            if (!await svc.HasAccessAsync(uid, id, ct))
                return Results.NotFound();
            var rows = await svc.GetPaymentsAsync(uid, id, ct);
            return Results.Ok(rows.Select(p => new DebtPaymentResponse(p.Id, p.AmountMinor, p.Date, p.Source.ToString(), p.Note)).ToList());
        });

        debts.MapPost("", async (SaveDebtRequest req, ClaimsPrincipal user, DebtService svc, CancellationToken ct) =>
        {
            if (ValidateDebt(req) is { } rejected)
                return rejected;
            var debt = await svc.CreateDebtAsync(UserId(user), new DebtInput(req.Name!, req.OriginalPrincipal, req.CurrentBalance), ct);
            return Results.Ok(ToResponse(new DebtSummary(debt)));
        }).AddEndpointFilter<AntiforgeryFilter>();

        // Rename or re-baseline. A debt that isn't the caller's is 404.
        debts.MapPut("/{id:int}", async (int id, SaveDebtRequest req, ClaimsPrincipal user, DebtService svc, CancellationToken ct) =>
        {
            if (ValidateDebt(req) is { } rejected)
                return rejected;
            return await svc.UpdateDebtAsync(UserId(user), id, new DebtInput(req.Name!, req.OriginalPrincipal, req.CurrentBalance), ct)
                ? Results.NoContent()
                : Results.NotFound();
        }).AddEndpointFilter<AntiforgeryFilter>();

        // Record a manual payment, clamped to the balance. The owner or an Editor member may pay; a cleared,
        // read-only, foreign or missing debt is a generic 400 that doesn't say which.
        debts.MapPost("/{id:int}/pay", async (int id, PayDebtRequest req, ClaimsPrincipal user, DebtService svc, CancellationToken ct) =>
        {
            if (req.Amount <= 0)
                return BadInput("Enter a positive amount.");
            if (req.Date is not { } date)
                return BadInput("Pick a date.");
            if (!TryMinor(req.Amount, out var rejected))
                return rejected!;
            if (await svc.IsArchivedAsync(UserId(user), id, ct))
                return BadInput("This debt is archived. Restore it before paying.");
            return await svc.RecordPaymentAsync(UserId(user), id, req.Amount, date, req.Note, ct)
                ? Results.NoContent()
                : BadInput("Couldn't record that — the debt may be cleared or unavailable.");
        }).AddEndpointFilter<AntiforgeryFilter>();

        // Correct a manual payment in place (owner or Editor member). A system row, a read-only or a foreign payment is a generic 400.
        debts.MapPut("/payments/{id:int}", async (int id, UpdateDebtPaymentRequest req,
            ClaimsPrincipal user, DebtService svc, CancellationToken ct) =>
        {
            if (req.Amount <= 0)
                return BadInput("Enter a positive amount.");
            if (req.Date is not { } date)
                return BadInput("Pick a date.");
            if (!TryMinor(req.Amount, out var rejected))
                return rejected!;
            return await svc.UpdatePaymentAsync(UserId(user), id, req.Amount, date, req.Note, ct)
                ? Results.NoContent()
                : BadInput("Couldn't update that — the payment may be system-generated or unavailable.");
        }).AddEndpointFilter<AntiforgeryFilter>();

        // True-up a debt to a real-world figure (a negative figure is clamped to zero).
        debts.MapPost("/{id:int}/reconcile", async (int id, ReconcileRequest req,
            ClaimsPrincipal user, DebtService svc, CancellationToken ct) =>
        {
            if (req.ActualBalance is not { } actual)
                return BadInput("Enter the actual balance.");
            if (req.Date is not { } date)
                return BadInput("Pick a date.");
            if (!TryMinor(actual, out var rejected))
                return rejected!;
            return await svc.ReconcileAsync(UserId(user), id, actual, date, ct)
                ? Results.NoContent()
                : Results.NotFound();
        }).AddEndpointFilter<AntiforgeryFilter>();

        debts.MapPost("/{id:int}/archive", async (int id, ClaimsPrincipal user, DebtService svc, CancellationToken ct) =>
            await svc.ArchiveDebtAsync(UserId(user), id, ct) ? Results.NoContent() : Results.NotFound()
        ).AddEndpointFilter<AntiforgeryFilter>();

        debts.MapPost("/{id:int}/restore", async (int id, ClaimsPrincipal user, DebtService svc, CancellationToken ct) =>
            await svc.RestoreDebtAsync(UserId(user), id, ct) ? Results.NoContent() : Results.NotFound()
        ).AddEndpointFilter<AntiforgeryFilter>();
    }
}
