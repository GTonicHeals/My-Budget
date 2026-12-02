using System.Security.Claims;
using MyBudget.Features.Budgeting.Domain;
using MyBudget.Features.Budgeting.Dtos;
using MyBudget.Features.Budgeting.Services;
using MyBudget.Features.Sharing.Services;

namespace MyBudget.Api;

public static partial class ApiEndpoints
{
    private static void MapTransactions(RouteGroupBuilder api)
    {
        var transactions = api.MapGroup("/transactions");

        // Paged, filtered ledger (newest-first by default). Filtering/paging run in SQL via the service.
        transactions.MapGet("", async (int? page, int? pageSize, string? search, int? categoryId,
            DateOnly? dateFrom, DateOnly? dateTo, string? sort, string? dir, string? kind, string? ownerId,
            ClaimsPrincipal user, TransactionService service, IJointBudgetResolver joint, CancellationToken ct) =>
        {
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
            // ownerId names whose ledger to read (default: the caller's ledger). The owner or any share member may
            // read; anyone else gets 403.
            var uid = UserId(user);
            var (_, owner) = await ResolveOwnerAsync(joint, uid, ownerId, ct);
            var access = await service.GetLedgerAccessAsync(uid, owner, ct);
            var result = access == LedgerAccess.None ? null : await service.GetLedgerPageAsync(uid, owner, query, ct);
            if (result is null)
                return NoBudgetAccess();
            var items = result.Items.Select(r => new TransactionListItem(
                r.Transaction.Id, r.Transaction.AmountMinor, r.Transaction.CategoryId, r.Transaction.Category.Name,
                r.Transaction.Category.Kind, r.Transaction.Date, r.Transaction.Description, r.Transaction.Merchant,
                r.Transaction.Type, r.LoggedBy)).ToList();
            return Results.Ok(new PagedTransactions(items, result.TotalItems, p, ps, access == LedgerAccess.Edit));
        });

        // Joint budget: req.OwnerId logs into a shared owner's ledger (an Editor share is required, else 403);
        // with none, an Active partner logs into the joint ledger. The caller is stamped as the creator.
        transactions.MapPost("", async (AddTransactionRequest req, ClaimsPrincipal user,
            TransactionService service, IJointBudgetResolver joint, CancellationToken ct) =>
        {
            var uid = UserId(user);
            var (_, target) = await ResolveOwnerAsync(joint, uid, req.OwnerId, ct);
            try
            {
                var created = await service.AddToLedgerAsync(uid, target, ToInput(req), ct);
                if (created is null)
                    return NoBudgetAccess();
                return Results.Ok(new TransactionResponse(
                    created.Id, created.AmountMinor, created.CategoryId, created.Date,
                    created.Description, created.Merchant));
            }
            catch (TransactionException ex)
            {
                return Results.Problem(detail: ex.Message, statusCode: StatusCodes.Status400BadRequest);
            }
        }).AddEndpointFilter<AntiforgeryFilter>();

        // Edit needs an Editor share on a shared owner's ledger (else 403); a row outside that ledger is 404
        // (ids aren't probeable).
        transactions.MapPut("/{id:int}", async (int id, AddTransactionRequest req, ClaimsPrincipal user,
            TransactionService service, IJointBudgetResolver joint, CancellationToken ct) =>
        {
            var uid = UserId(user);
            var (_, target) = await ResolveOwnerAsync(joint, uid, req.OwnerId, ct);
            if (await service.GetLedgerAccessAsync(uid, target, ct) != LedgerAccess.Edit)
                return NoBudgetAccess();
            try
            {
                return await service.UpdateInLedgerAsync(uid, target, id, ToInput(req), ct) ? Results.NoContent() : Results.NotFound();
            }
            catch (TransactionException ex)
            {
                return Results.Problem(detail: ex.Message, statusCode: StatusCodes.Status400BadRequest);
            }
        }).AddEndpointFilter<AntiforgeryFilter>();

        transactions.MapDelete("/{id:int}", async (int id, string? ownerId, ClaimsPrincipal user,
            TransactionService service, IJointBudgetResolver joint, CancellationToken ct) =>
        {
            var uid = UserId(user);
            var (_, target) = await ResolveOwnerAsync(joint, uid, ownerId, ct);
            if (await service.GetLedgerAccessAsync(uid, target, ct) != LedgerAccess.Edit)
                return NoBudgetAccess();
            return await service.DeleteInLedgerAsync(uid, target, id, ct) ? Results.NoContent() : Results.NotFound();
        }).AddEndpointFilter<AntiforgeryFilter>();
    }

    private static TransactionInput ToInput(AddTransactionRequest req) =>
        new(req.CategoryId, req.Amount, req.Date, Description: req.Description, Merchant: req.Merchant);
}
