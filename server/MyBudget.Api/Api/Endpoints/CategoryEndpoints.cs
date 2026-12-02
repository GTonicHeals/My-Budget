using System.Security.Claims;
using MyBudget.Features.Budgeting;
using MyBudget.Features.Budgeting.Domain;
using MyBudget.Features.Budgeting.Services;

namespace MyBudget.Api;

public static partial class ApiEndpoints
{
    private static void MapCategories(RouteGroupBuilder api)
    {
        var categories = api.MapGroup("/categories");

        // Active categories for the pickers. Seeds the default set on a user's first call.
        categories.MapGet("", async (string? ownerId, ClaimsPrincipal user, CategoryService service, CancellationToken ct) =>
        {
            var uid = UserId(user);
            if (!BudgetAccess.IsOwnBudget(uid, ownerId))
                return BudgetAccess.Forbidden();
            await service.EnsureDefaultsAsync(uid, ct);
            var rows = await service.GetActiveAsync(uid, ct);
            return Results.Ok(rows.Select(c => new CategoryResponse(c.Id, c.Name, c.Kind, c.Group, c.ColorHex, c.Icon)));
        });

        // Every category the user owns, archived included.
        categories.MapGet("/all", async (ClaimsPrincipal user, CategoryService service, CancellationToken ct) =>
        {
            var uid = UserId(user);
            await service.EnsureDefaultsAsync(uid, ct);
            var rows = await service.GetAllAsync(uid, ct);
            return Results.Ok(rows.Select(c =>
                new CategoryAdminResponse(c.Id, c.Name, c.Kind, c.Group, c.ColorHex, c.Icon, c.IsArchived, c.ShowWeekly)));
        });

        // A CategoryException on create/update is a validation message (empty/too long/duplicate name,
        // or a category that isn't the caller's): surface it as 400 ProblemDetails for the SPA to show.
        categories.MapPost("", async (CreateCategoryRequest req, ClaimsPrincipal user, CategoryService service, CancellationToken ct) =>
        {
            try
            {
                var uid = UserId(user);
                var created = await service.CreateAsync(uid, req.Name, req.Kind, req.ColorHex, req.ShowWeekly, ct);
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
            CategoryService service, CancellationToken ct) =>
        {
            try
            {
                await service.UpdateAsync(UserId(user), id, req.Name, req.ColorHex, req.ShowWeekly, ct);
                return Results.NoContent();
            }
            catch (CategoryException ex)
            {
                return Results.Problem(detail: ex.Message, statusCode: StatusCodes.Status400BadRequest);
            }
        }).AddEndpointFilter<AntiforgeryFilter>();

        categories.MapPost("/{id:int}/group", (int id, SetGroupRequest req, ClaimsPrincipal user,
            CategoryService service, CancellationToken ct) =>
            OwnedAsync(() => service.SetGroupAsync(UserId(user), id, req.Group, ct)))
            .AddEndpointFilter<AntiforgeryFilter>();

        categories.MapPost("/{id:int}/weekly", (int id, SetShowWeeklyRequest req, ClaimsPrincipal user,
            CategoryService service, CancellationToken ct) =>
            OwnedAsync(() => service.SetShowWeeklyAsync(UserId(user), id, req.ShowWeekly, ct)))
            .AddEndpointFilter<AntiforgeryFilter>();

        categories.MapPost("/{id:int}/archive", (int id, ClaimsPrincipal user, CategoryService service, CancellationToken ct) =>
            OwnedAsync(() => service.ArchiveAsync(UserId(user), id, ct)))
            .AddEndpointFilter<AntiforgeryFilter>();

        categories.MapPost("/{id:int}/restore", (int id, ClaimsPrincipal user, CategoryService service, CancellationToken ct) =>
            OwnedAsync(() => service.RestoreAsync(UserId(user), id, ct)))
            .AddEndpointFilter<AntiforgeryFilter>();
    }

    // Owner check failed or category missing: 404, without disclosing which.
    private static async Task<IResult> OwnedAsync(Func<Task> action)
    {
        try { await action(); return Results.NoContent(); }
        catch (CategoryException) { return Results.NotFound(); }
    }
}
