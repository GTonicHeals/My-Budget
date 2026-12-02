using System.Security.Claims;
using MyBudget.Features.Budgeting.Domain;
using MyBudget.Features.Budgeting.Dtos;
using MyBudget.Features.Budgeting.Services;
using MyBudget.Features.Sharing.Services;

namespace MyBudget.Api;

public static partial class ApiEndpoints
{
    private static void MapCategories(RouteGroupBuilder api)
    {
        var categories = api.MapGroup("/categories");

        // Active categories for the pickers. ownerId returns that owner's categories when the caller may read
        // their budget (the owner or any share member), else 403. Seeds the default set on a user's first call.
        categories.MapGet("", async (string? ownerId, ClaimsPrincipal user, CategoryService service,
            TransactionService transactions, IJointBudgetResolver joint, CancellationToken ct) =>
        {
            var uid = UserId(user);
            var (_, owner) = await ResolveOwnerAsync(joint, uid, ownerId, ct);
            if (owner != uid && await transactions.GetLedgerAccessAsync(uid, owner, ct) == LedgerAccess.None)
                return NoBudgetAccess();
            if (owner == uid)
                await service.EnsureDefaultsAsync(uid, ct);
            var rows = await service.GetActiveAsync(owner, ct);
            return Results.Ok(rows.Select(c => new CategoryResponse(c.Id, c.Name, c.Kind, c.Group, c.ColorHex, c.Icon)));
        });

        // Every category of the caller's ledger (their own, or the joint ledger's), archived included.
        categories.MapGet("/all", async (ClaimsPrincipal user, CategoryService service,
            IJointBudgetResolver joint, CancellationToken ct) =>
        {
            var uid = UserId(user);
            var ledger = await joint.GetLedgerUserIdAsync(uid, ct);
            if (ledger == uid)
                await service.EnsureDefaultsAsync(uid, ct);
            var rows = await service.GetAllAsync(ledger, ct);
            return Results.Ok(rows.Select(c =>
                new CategoryAdminResponse(c.Id, c.Name, c.Kind, c.Group, c.ColorHex, c.Icon, c.IsArchived, c.ShowWeekly)));
        });

        // A CategoryException on create/update is a validation message (empty/too long/duplicate name,
        // or a category that isn't the caller's): surface it as 400 ProblemDetails for the SPA to show.
        // Writes go to the caller's ledger: their own budget, or the joint ledger for an Active Editor partner.
        categories.MapPost("", async (CreateCategoryRequest req, ClaimsPrincipal user, CategoryService service,
            IJointBudgetResolver joint, CancellationToken ct) =>
        {
            try
            {
                var actor = UserId(user);
                var uid = await joint.GetLedgerUserIdAsync(actor, ct);
                var created = await service.CreateAsync(uid, req.Name, req.Kind, req.ColorHex, req.ShowWeekly, actor, ct);
                // Expense categories carry a zero-based group; apply it when it isn't the default Essentials.
                var group = req.Kind == CategoryKind.Expense ? req.Group : BudgetGroup.Essentials;
                if (group != BudgetGroup.Essentials)
                    await service.SetGroupAsync(uid, created.Id, group, ct);
                return Results.Ok(new CategoryAdminResponse(
                    created.Id, created.Name, created.Kind, group, created.ColorHex, created.Icon, created.IsArchived,
                    created.ShowWeekly));
            }
            catch (CategoryException ex)
            {
                return Results.Problem(detail: ex.Message, statusCode: StatusCodes.Status400BadRequest);
            }
        }).AddEndpointFilter<AntiforgeryFilter>();

        categories.MapPut("/{id:int}", async (int id, UpdateCategoryRequest req, ClaimsPrincipal user,
            CategoryService service, IJointBudgetResolver joint, CancellationToken ct) =>
        {
            try
            {
                await service.UpdateAsync(await joint.GetLedgerUserIdAsync(UserId(user), ct), id, req.Name, req.ColorHex, req.ShowWeekly, UserId(user), ct);
                return Results.NoContent();
            }
            catch (CategoryException ex)
            {
                return Results.Problem(detail: ex.Message, statusCode: StatusCodes.Status400BadRequest);
            }
        }).AddEndpointFilter<AntiforgeryFilter>();

        categories.MapPost("/{id:int}/group", (int id, SetGroupRequest req, ClaimsPrincipal user,
            CategoryService service, IJointBudgetResolver joint, CancellationToken ct) =>
            OwnedAsync(async () => await service.SetGroupAsync(await joint.GetLedgerUserIdAsync(UserId(user), ct), id, req.Group, ct)))
            .AddEndpointFilter<AntiforgeryFilter>();

        categories.MapPost("/{id:int}/weekly", (int id, SetShowWeeklyRequest req, ClaimsPrincipal user,
            CategoryService service, IJointBudgetResolver joint, CancellationToken ct) =>
            OwnedAsync(async () => await service.SetShowWeeklyAsync(await joint.GetLedgerUserIdAsync(UserId(user), ct), id, req.ShowWeekly, ct)))
            .AddEndpointFilter<AntiforgeryFilter>();

        categories.MapPost("/{id:int}/archive", (int id, ClaimsPrincipal user, CategoryService service,
            IJointBudgetResolver joint, CancellationToken ct) =>
            OwnedAsync(async () => await service.ArchiveAsync(await joint.GetLedgerUserIdAsync(UserId(user), ct), id, UserId(user), ct)))
            .AddEndpointFilter<AntiforgeryFilter>();

        categories.MapPost("/{id:int}/restore", (int id, ClaimsPrincipal user, CategoryService service,
            IJointBudgetResolver joint, CancellationToken ct) =>
            OwnedAsync(async () => await service.RestoreAsync(await joint.GetLedgerUserIdAsync(UserId(user), ct), id, UserId(user), ct)))
            .AddEndpointFilter<AntiforgeryFilter>();
    }

    // Owner check failed or category missing: 404, without disclosing which.
    private static async Task<IResult> OwnedAsync(Func<Task> action)
    {
        try { await action(); return Results.NoContent(); }
        catch (CategoryException) { return Results.NotFound(); }
    }
}
