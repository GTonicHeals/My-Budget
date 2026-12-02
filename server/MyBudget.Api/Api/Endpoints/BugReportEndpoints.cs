using System.Security.Claims;
using MyBudget.Features.BugReports.Domain;
using MyBudget.Features.BugReports.Dtos;
using MyBudget.Features.BugReports.Services;
using MyBudget.Features.Versioning;
using MyBudget.Security;

namespace MyBudget.Api;

public static partial class ApiEndpoints
{
    // Bug reports are always personal. Status is admin-driven (read-only here) and the app version is
    // stamped from the server's own changelog, never taken from the request.
    private static void MapBugReports(RouteGroupBuilder api)
    {
        var bugReports = api.MapGroup("/bugreports");

        bugReports.MapGet("", async (ClaimsPrincipal user, BugReportService svc, CancellationToken ct) =>
            Results.Ok((await svc.GetMineAsync(UserId(user), ct)).Select(ToResponse).ToList()));

        bugReports.MapPost("", async (CreateBugReportRequest req, ClaimsPrincipal user, BugReportService svc, CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(req.Title) || string.IsNullOrWhiteSpace(req.Description))
                return BadInput("Title and description are required.");
            if (req.Title.Trim().Length > BugReport.TitleMaxLength)
                return BadInput($"Title must be {BugReport.TitleMaxLength} characters or fewer.");
            if (req.Description.Trim().Length > BugReport.DescriptionMaxLength)
                return BadInput($"Description must be {BugReport.DescriptionMaxLength} characters or fewer.");
            if (req.Page?.Trim().Length > BugReport.PageMaxLength)
                return BadInput($"Page must be {BugReport.PageMaxLength} characters or fewer.");
            try
            {
                var saved = await svc.CreateAsync(UserId(user),
                    new BugReportInput(req.Title, req.Description, req.Severity, req.Page),
                    AppChangelog.CurrentVersion, ct);
                return Results.Ok(ToResponse(saved));
            }
            catch (ArgumentException ex)
            {
                return BadInput(ex.Message);
            }
        }).AddEndpointFilter<AntiforgeryFilter>();

        bugReports.MapDelete("/{id:int}", async (int id, ClaimsPrincipal user, BugReportService svc, CancellationToken ct) =>
            await svc.DeleteMineAsync(UserId(user), id, ct) ? Results.NoContent() : Results.NotFound())
            .AddEndpointFilter<AntiforgeryFilter>();
    }

    private static BugReportResponse ToResponse(BugReport r) =>
        new(r.Id, r.Title, r.Description, r.Severity, r.Status, r.Page, r.AppVersion, r.CreatedAt);
}
