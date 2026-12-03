using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using MyBudget.Data;
using MyBudget.Features.Sharing.Services;

namespace MyBudget.Api;

public static partial class ApiEndpoints
{
    // Joint budget lifecycle (family/joint/*). The caller comes from the principal; IJointBudgetService scopes every
    // action to the caller's own joint row, so an unknown or foreign id never reveals anything.
    private const string JointNotFound = "There's no joint budget request to act on.";

    private static IResult JointResult(JointActionStatus status) => status switch
    {
        JointActionStatus.Ok => Results.NoContent(),
        JointActionStatus.NotAPartner => Results.Problem(
            detail: "You can only start a joint budget with a confirmed family partner.", statusCode: StatusCodes.Status400BadRequest),
        JointActionStatus.CannotPartnerSelf => Results.Problem(
            detail: "You can't start a joint budget with yourself.", statusCode: StatusCodes.Status400BadRequest),
        JointActionStatus.AlreadyLinked => Results.Problem(
            detail: "One of you is already in a joint budget.", statusCode: StatusCodes.Status409Conflict),
        _ => Results.Problem(detail: JointNotFound, statusCode: StatusCodes.Status404NotFound),
    };

    private static IResult JointImportResult(int? count) => count is { } n
        ? Results.Ok(new JointImportResponse(n))
        : Results.Problem(detail: JointNotFound, statusCode: StatusCodes.Status404NotFound);

    private static void MapFamilyJoint(RouteGroupBuilder family)
    {
        var joint = family.MapGroup("/joint");

        joint.MapPost("/propose", async (JointProposeRequest req, ClaimsPrincipal user, IJointBudgetService svc, CancellationToken ct) =>
            JointResult(await svc.ProposeAsync(UserId(user), req.PartnerUserId ?? "", req.UseMyBudget, ct))
        ).AddEndpointFilter<AntiforgeryFilter>();

        joint.MapPost("/accept", async (ClaimsPrincipal user, IJointBudgetService svc, CancellationToken ct) =>
            JointResult(await svc.AcceptAsync(UserId(user), ct))
        ).AddEndpointFilter<AntiforgeryFilter>();

        joint.MapPost("/decline", async (ClaimsPrincipal user, IJointBudgetService svc, CancellationToken ct) =>
            JointResult(await svc.DeclineAsync(UserId(user), ct))
        ).AddEndpointFilter<AntiforgeryFilter>();

        joint.MapPost("/cancel", async (ClaimsPrincipal user, IJointBudgetService svc, CancellationToken ct) =>
            JointResult(await svc.CancelAsync(UserId(user), ct))
        ).AddEndpointFilter<AntiforgeryFilter>();

        joint.MapPost("/leave", async (ClaimsPrincipal user, IJointBudgetService svc, CancellationToken ct) =>
            JointResult(await svc.LeaveAsync(UserId(user), ct))
        ).AddEndpointFilter<AntiforgeryFilter>();

        joint.MapPost("/import-recurring", async (ClaimsPrincipal user, IJointBudgetService svc, CancellationToken ct) =>
            JointImportResult(await svc.ImportRecurringAsync(UserId(user), ct))
        ).AddEndpointFilter<AntiforgeryFilter>();

        joint.MapPost("/import-transactions", async (JointImportTransactionsRequest req, ClaimsPrincipal user,
            IJointBudgetService svc, IDbContextFactory<AppDbContext> dbFactory, TimeProvider clock, CancellationToken ct) =>
        {
            // A missing `since` binds to DateOnly.MinValue, which would silently import the whole history.
            if (req.Since == DateOnly.MinValue)
                return Results.Problem(detail: "Pick a start date.", statusCode: StatusCodes.Status400BadRequest);
            if (req.Since > await TodayForAsync(dbFactory, clock, UserId(user), ct))
                return Results.Problem(detail: "Pick a date that isn't in the future.", statusCode: StatusCodes.Status400BadRequest);
            return JointImportResult(await svc.ImportTransactionsAsync(UserId(user), req.Since, ct));
        }).AddEndpointFilter<AntiforgeryFilter>();
    }
}
