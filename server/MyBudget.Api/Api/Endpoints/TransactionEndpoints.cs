using System.Security.Claims;
using MyBudget.Features.Budgeting;
using MyBudget.Features.Budgeting.Domain;
using MyBudget.Features.Budgeting.Dtos;
using MyBudget.Features.Budgeting.Services;

namespace MyBudget.Api;

public static partial class ApiEndpoints
{
    private static void MapTransactions(RouteGroupBuilder api)
    {
        var transactions = api.MapGroup("/transactions");

        // Paged, filtered ledger (newest-first by default). Filtering/paging run in SQL via the service.
        transactions.MapGet("", async (int? page, int? pageSize, string? search, int? categoryId,
            DateOnly? dateFrom, DateOnly? dateTo, string? sort, string? dir, string? kind, string? ownerId,
            ClaimsPrincipal user, TransactionService service, CancellationToken ct) =>
        {
            var uid = UserId(user);
            if (!BudgetAccess.IsOwnBudget(uid, ownerId))
                return BudgetAccess.Forbidden();

            var p = Math.Max(0, page ?? 0);
            var ps = Math.Clamp(pageSize ?? 25, 1, 100);

            // A single column+direction sort (the grid's clickable headers); unknown columns fall back
            // to the service's default newest-first ordering.
            IReadOnlyList<TransactionSort>? sorts = null;
            if (!string.IsNullOrWhiteSpace(sort) && Enum.TryParse<TransactionSortColumn>(sort, true, out var col))
                sorts = [new TransactionSort(col, !string.Equals(dir, "asc", StringComparison.OrdinalIgnoreCase))];

            CategoryKind? kindFilter = Enum.TryParse<CategoryKind>(kind, true, out var k) ? k : null;

            var query = new TransactionQuery(p, ps, Sorts: sorts, Search: search,
                CategoryId: categoryId, DateFrom: dateFrom, DateTo: dateTo, Kind: kindFilter);
            var result = await service.GetPagedTransactionsAsync(uid, query, ct);
            var items = result.Items.Select(t => new TransactionListItem(
                t.Id, t.AmountMinor, t.CategoryId, t.Category.Name, t.Category.Kind, t.Date,
                t.Description, t.Merchant, t.Type)).ToList();
            return Results.Ok(new PagedTransactions(items, result.TotalItems, p, ps));
        });

        transactions.MapPost("", async (AddTransactionRequest req, ClaimsPrincipal user,
            TransactionService service, CancellationToken ct) =>
        {
            var uid = UserId(user);
            if (!BudgetAccess.IsOwnBudget(uid, req.OwnerId))
                return BudgetAccess.Forbidden();
            try
            {
                var created = await service.AddAsync(uid, ToInput(req), ct);
                return Results.Ok(new TransactionResponse(
                    created.Id, created.AmountMinor, created.CategoryId, created.Date,
                    created.Description, created.Merchant));
            }
            catch (TransactionException ex)
            {
                return Results.Problem(detail: ex.Message, statusCode: StatusCodes.Status400BadRequest);
            }
        }).AddEndpointFilter<AntiforgeryFilter>();

        // A row that isn't the caller's is 404 (ids aren't probeable).
        transactions.MapPut("/{id:int}", async (int id, AddTransactionRequest req, ClaimsPrincipal user,
            TransactionService service, CancellationToken ct) =>
        {
            var uid = UserId(user);
            if (!BudgetAccess.IsOwnBudget(uid, req.OwnerId))
                return BudgetAccess.Forbidden();
            try
            {
                return await service.UpdateAsync(uid, id, ToInput(req), ct) ? Results.NoContent() : Results.NotFound();
            }
            catch (TransactionException ex)
            {
                return Results.Problem(detail: ex.Message, statusCode: StatusCodes.Status400BadRequest);
            }
        }).AddEndpointFilter<AntiforgeryFilter>();

        transactions.MapDelete("/{id:int}", async (int id, string? ownerId, ClaimsPrincipal user,
            TransactionService service, CancellationToken ct) =>
        {
            var uid = UserId(user);
            if (!BudgetAccess.IsOwnBudget(uid, ownerId))
                return BudgetAccess.Forbidden();
            return await service.DeleteAsync(uid, id, ct) ? Results.NoContent() : Results.NotFound();
        }).AddEndpointFilter<AntiforgeryFilter>();
    }

    private static TransactionInput ToInput(AddTransactionRequest req) =>
        new(req.CategoryId, req.Amount, req.Date, Description: req.Description, Merchant: req.Merchant);
}
