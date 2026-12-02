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
            var (goals, debts) = await service.GetAllocationOptionsAsync(uid, ct);
            return Results.Ok(new RecurringStateResponse(
                items,
                goals.Select(g => new RecurringSavingsOption(g.Id, g.Name)).ToList(),
                debts.Select(d => new RecurringDebtOption(d.Id, d.Name, d.BalanceMinor)).ToList()));
        });

        recurring.MapPost("", async (SaveRecurringRequest req, ClaimsPrincipal user,
            RecurringTransactionService service, ILogger<RecurringTransactionService> logger, CancellationToken ct) =>
        {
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

    private static RecurringTransactionInput ToInput(SaveRecurringRequest req) =>
        new(req.CategoryId, req.Amount, req.Frequency, req.StartDate, Description: req.Description,
            SavingsAccountId: req.SavingsAccountId, SavingsAllocationAmount: req.SavingsAllocationAmount,
            SavingsAllocationPercentage: req.SavingsAllocationPercentage,
            DebtId: req.DebtId, DebtAllocationAmount: req.DebtAllocationAmount);

    private static RecurringItemResponse ToResponse(RecurringTransaction r) =>
        new(r.Id, r.CategoryId, r.Category.Name, r.Category.Kind, r.AmountMinor, r.Frequency,
            r.StartDate, r.NextDueDate, r.IsActive, r.Description,
            r.SavingsAccountId, r.SavingsAccount?.Name, r.SavingsAllocationAmountMinor, r.SavingsAllocationPercentage,
            r.DebtId, r.Debt?.Name, r.DebtAllocationAmountMinor);
}
