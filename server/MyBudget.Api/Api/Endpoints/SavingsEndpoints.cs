using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using MyBudget.Common;
using MyBudget.Data;
using MyBudget.Features.Savings.Dtos;
using MyBudget.Features.Savings.Services;
using MyBudget.Features.Sharing.Services;

namespace MyBudget.Api;

public static partial class ApiEndpoints
{
    // A dollar input must have at most two decimals and be in range; a bad one is a 400 with the reason.
    private static bool TryMinor(decimal dollars, out IResult? rejected)
    {
        rejected = Money.TryToMinor(dollars, out _, out var error) ? null : BadInput(error);
        return rejected is null;
    }

    private static SavingsAccountResponse ToResponse(SavingsAccountSummary s) =>
        new(s.Account.Id, s.Account.Name, s.BalanceMinor, s.TargetMinor, s.Progress, s.RemainingMinor,
            s.IsOwned, s.Account.IsArchived, s.Account.Currency);

    private static void MapSavings(RouteGroupBuilder api)
    {
        // Every writer reads and writes a goal row whose balance is a concurrency token, so any of them can
        // lose a race with a deposit or transfer. One group filter turns that into a 409 for all of them.
        var savings = api.MapGroup("/savings").AddEndpointFilter<BalanceConflictFilter>();

        // The whole page in one read.
        savings.MapGet("", async (ClaimsPrincipal user, SavingsService svc, ITransferService transfers, CancellationToken ct) =>
        {
            var uid = UserId(user);
            var active = await svc.GetAccountsAsync(uid, ct);
            var archived = await svc.GetArchivedAccountsAsync(uid, ct);
            var checking = await transfers.GetCheckingBalanceMinorAsync(uid, ct);
            var destinations = await transfers.GetTransferDestinationsAsync(uid, ct);
            return Results.Ok(new SavingsStateResponse(
                active.Select(ToResponse).ToList(),
                archived.Select(ToResponse).ToList(),
                checking,
                destinations.Select(d => new TransferDestinationResponse(d.Account.Id, d.Account.Name, d.IsOwned, d.OwnerDisplayName)).ToList()));
        });

        // A goal's activity, newest first, for its owner or a member. Anyone else gets 404.
        savings.MapGet("/{id:int}/contributions", async (int id, ClaimsPrincipal user, SavingsService svc, CancellationToken ct) =>
        {
            var uid = UserId(user);
            if (!await svc.HasAccessAsync(uid, id, ct))
                return Results.NotFound();
            var rows = await svc.GetContributionsAsync(uid, id, ct);
            return Results.Ok(rows.Select(c => new SavingsContributionResponse(c.Id, c.AmountMinor, c.Date, c.Source.ToString(), c.Note)).ToList());
        });

        savings.MapPost("", async (SaveSavingsRequest req, ClaimsPrincipal user, SavingsService svc, CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(req.Name))
                return BadInput("Give the account a name.");
            var target = req.Target is > 0 ? req.Target : null;
            if (target is { } t && !TryMinor(t, out var rejected))
                return rejected!;
            var goal = await svc.CreateAccountAsync(UserId(user), new SavingsAccountInput(req.Name, target), ct);
            return Results.Ok(ToResponse(new SavingsAccountSummary(goal)));
        }).AddEndpointFilter<AntiforgeryFilter>();

        savings.MapPut("/{id:int}", async (int id, SaveSavingsRequest req, ClaimsPrincipal user, SavingsService svc, CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(req.Name))
                return BadInput("Give the account a name.");
            var target = req.Target is > 0 ? req.Target : null;
            if (target is { } t && !TryMinor(t, out var rejected))
                return rejected!;
            return await svc.UpdateAccountAsync(UserId(user), id, new SavingsAccountInput(req.Name, target), ct)
                ? Results.NoContent() : Results.NotFound();
        }).AddEndpointFilter<AntiforgeryFilter>();

        // Manual deposit or withdrawal (owner or Editor member). A missing, foreign or read-only goal is a generic
        // 400 that doesn't say which.
        savings.MapPost("/{id:int}/adjust", async (int id, AdjustSavingsRequest req, ClaimsPrincipal user, SavingsService svc, CancellationToken ct) =>
        {
            if (req.Amount <= 0)
                return BadInput("Enter a positive amount.");
            if (req.Date is not { } date)
                return BadInput("Pick a date.");
            if (!TryMinor(req.Amount, out var rejected))
                return rejected!;
            if (await svc.IsArchivedAsync(UserId(user), id, ct))
                return BadInput("This savings goal is archived. Restore it before adding or withdrawing.");
            return await svc.AdjustAsync(UserId(user), id, req.Amount, date, req.IsWithdrawal, req.Note, ct)
                ? Results.NoContent()
                : BadInput("Couldn't record that — the pot may be read-only or unavailable.");
        }).AddEndpointFilter<AntiforgeryFilter>();

        // Correct a manual entry in place (owner or Editor member). A bad amount, a system row or a foreign or
        // read-only entry is a generic 400.
        savings.MapPut("/contributions/{id:int}", async (int id, UpdateSavingsContributionRequest req,
            ClaimsPrincipal user, SavingsService svc, CancellationToken ct) =>
        {
            if (req.Amount <= 0)
                return BadInput("Enter a positive amount.");
            if (req.Date is not { } date)
                return BadInput("Pick a date.");
            if (!TryMinor(req.Amount, out var rejected))
                return rejected!;
            return await svc.UpdateContributionAsync(UserId(user), id, req.Amount, date, req.IsWithdrawal, req.Note, ct)
                ? Results.NoContent()
                : BadInput("Couldn't update that — the entry may be system-generated or unavailable.");
        }).AddEndpointFilter<AntiforgeryFilter>();

        // True-up a goal to a real-world figure (a negative figure is clamped to zero).
        savings.MapPost("/{id:int}/reconcile", async (int id, ReconcileRequest req,
            ClaimsPrincipal user, SavingsService svc, CancellationToken ct) =>
        {
            if (req.ActualBalance is not { } actual)
                return BadInput("Enter the actual balance.");
            if (req.Date is not { } date)
                return BadInput("Pick a date.");
            if (!TryMinor(actual, out var rejected))
                return rejected!;
            return await svc.ReconcileAsync(UserId(user), id, actual, date, ct)
                ? Results.NoContent()
                : BadInput("Couldn't reconcile — the pot may be read-only or unavailable.");
        }).AddEndpointFilter<AntiforgeryFilter>();

        savings.MapPost("/{id:int}/archive", async (int id, ClaimsPrincipal user, SavingsService svc, CancellationToken ct) =>
            await svc.ArchiveAccountAsync(UserId(user), id, ct) ? Results.NoContent() : Results.NotFound()
        ).AddEndpointFilter<AntiforgeryFilter>();

        savings.MapPost("/{id:int}/restore", async (int id, ClaimsPrincipal user, SavingsService svc, CancellationToken ct) =>
            await svc.RestoreAccountAsync(UserId(user), id, ct) ? Results.NoContent() : Results.NotFound()
        ).AddEndpointFilter<AntiforgeryFilter>();

        // Only an archived goal can be deleted; anything else is 404.
        savings.MapDelete("/{id:int}", async (int id, ClaimsPrincipal user, SavingsService svc, CancellationToken ct) =>
            await svc.DeleteAccountAsync(UserId(user), id, ct) ? Results.NoContent() : Results.NotFound()
        ).AddEndpointFilter<AntiforgeryFilter>();

        // Move funds from Checking or another goal into a goal; the goals involved must be the caller's or shared
        // with them as Editor. Domain failures are 400.
        savings.MapPost("/transfer", async (SavingsTransferRequest req, ClaimsPrincipal user,
            ITransferService transfers, IJointBudgetResolver joint, IDbContextFactory<AppDbContext> dbFactory,
            TimeProvider clock, CancellationToken ct) =>
        {
            if (!TryMinor(req.Amount, out var rejected))
                return rejected!;
            var uid = UserId(user);
            // Dated on the calendar of the ledger the transfer is posted to.
            var date = await TodayForAsync(dbFactory, clock, await joint.GetLedgerUserIdAsync(uid, ct), ct);
            try
            {
                if (req.SourceKind == TransferSourceKind.Checking)
                    await transfers.AllocateFromCheckingAsync(uid, req.ToAccountId, req.Amount, date, req.Memo, ct);
                else
                    await transfers.ExecuteSavingsTransferAsync(uid, req.FromAccountId, req.ToAccountId, req.Amount, date, req.Memo, ct);
                return Results.NoContent();
            }
            catch (TransferException ex)
            {
                return BadInput(ex.Message);
            }
        }).AddEndpointFilter<AntiforgeryFilter>();
    }
}
