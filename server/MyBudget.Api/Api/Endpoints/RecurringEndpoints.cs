using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using MyBudget.Features.Budgeting.Domain;
using MyBudget.Features.Budgeting.Dtos;
using MyBudget.Features.Budgeting.Services;

namespace MyBudget.Api;

public static partial class ApiEndpoints
{
    private const string RecurringChanged = "That recurring item just changed. Please try again.";

    private static IResult RecurringConflict() =>
        Results.Problem(detail: RecurringChanged, statusCode: StatusCodes.Status409Conflict);

    private static void MapRecurring(RouteGroupBuilder api)
    {
        var recurring = api.MapGroup("/recurring");

        // Materialises anything due first (idempotent), then lists the caller's items.
        recurring.MapGet("", async (ClaimsPrincipal user, RecurringTransactionService service, CancellationToken ct) =>
        {
            var uid = UserId(user);
            await service.TryGenerateDueForUserAsync(uid, ct);
            var items = (await service.GetAllAsync(uid, ct)).Select(ToResponse).ToList();
            return Results.Ok(new RecurringStateResponse(items, [], []));
        });

        recurring.MapPost("", async (SaveRecurringRequest req, ClaimsPrincipal user,
            RecurringTransactionService service, ILogger<RecurringTransactionService> logger, CancellationToken ct) =>
        {
            if (AllocationRejection(req) is { } rejected)
                return rejected;
            var uid = UserId(user);
            try
            {
                await service.AddAsync(uid, ToInput(req), ct);
            }
            catch (RecurringTransactionException ex)
            {
                return BadInput(ex.Message);
            }

            // The item is saved. A start date of today or earlier is due immediately, but if generating fails the
            // client must not see a 500 (a retry would duplicate the item); the next read or daily pass catches up.
            try
            {
                await service.TryGenerateDueForUserAsync(uid, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Generating after creating a recurring item failed for user {UserId}.", uid);
            }
            return Results.NoContent();
        }).AddEndpointFilter<AntiforgeryFilter>();

        // A row that isn't the caller's is 404 (ids aren't probeable).
        recurring.MapPut("/{id:int}", async (int id, SaveRecurringRequest req, ClaimsPrincipal user,
            RecurringTransactionService service, CancellationToken ct) =>
        {
            if (AllocationRejection(req) is { } rejected)
                return rejected;
            try
            {
                return await service.UpdateAsync(UserId(user), id, ToInput(req), ct) ? Results.NoContent() : Results.NotFound();
            }
            catch (RecurringTransactionException ex)
            {
                return BadInput(ex.Message);
            }
            catch (DbUpdateConcurrencyException)
            {
                return RecurringConflict();
            }
        }).AddEndpointFilter<AntiforgeryFilter>();

        recurring.MapPost("/{id:int}/toggle", async (int id, SetRecurringActiveRequest req, ClaimsPrincipal user,
            RecurringTransactionService service, CancellationToken ct) =>
        {
            try
            {
                return await service.SetActiveAsync(UserId(user), id, req.IsActive, ct) ? Results.NoContent() : Results.NotFound();
            }
            catch (DbUpdateConcurrencyException)
            {
                return RecurringConflict();
            }
        }).AddEndpointFilter<AntiforgeryFilter>();

        recurring.MapDelete("/{id:int}", async (int id, ClaimsPrincipal user,
            RecurringTransactionService service, CancellationToken ct) =>
        {
            try
            {
                return await service.DeleteAsync(UserId(user), id, ct) ? Results.NoContent() : Results.NotFound();
            }
            catch (DbUpdateConcurrencyException)
            {
                return RecurringConflict();
            }
        }).AddEndpointFilter<AntiforgeryFilter>();
    }

    // Savings goals and debts don't exist yet, so any id the client sends can't name one of the caller's.
    private static IResult? AllocationRejection(SaveRecurringRequest req) =>
        req.SavingsAccountId is not null ? BadInput("That savings goal isn't available.")
        : req.DebtId is not null ? BadInput("That debt isn't available.")
        : null;

    private static RecurringTransactionInput ToInput(SaveRecurringRequest req) =>
        new(req.CategoryId, req.Amount, req.Frequency, req.StartDate, Description: req.Description);

    private static RecurringItemResponse ToResponse(RecurringTransaction r) =>
        new(r.Id, r.CategoryId, r.Category.Name, r.Category.Kind, r.AmountMinor, r.Frequency,
            r.StartDate, r.NextDueDate, r.IsActive, r.Description,
            null, null, null, null, null, null, null);
}
