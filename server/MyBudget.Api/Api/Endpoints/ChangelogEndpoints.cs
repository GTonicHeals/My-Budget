using System.Globalization;
using System.Security.Claims;
using MyBudget.Features.Versioning;
using MyBudget.Security;

namespace MyBudget.Api;

public static partial class ApiEndpoints
{
    // Release notes are static data, so /changelog has no per-user content (it still sits behind /api auth).
    // The launch-card state is per account: userId from claims only, and the POST ignores any body and
    // always stamps the server's own current money version.
    private static void MapChangelog(RouteGroupBuilder api)
    {
        api.MapGet("/changelog", () => Results.Ok(BuildChangelogResponse(
            AppChangelog.Releases, AppChangelog.CurrentVersion, AppChangelog.CurrentMoneyVersion)));

        var whatsNew = api.MapGroup("/money/whats-new");
        whatsNew.MapGet("", async (ClaimsPrincipal user, MoneyWhatsNewService svc, CancellationToken ct) =>
        {
            var current = AppChangelog.CurrentMoneyVersion;
            return Results.Ok(new MoneyWhatsNewResponse(current, await svc.HasSeenAsync(UserId(user), current, ct)));
        });
        whatsNew.MapPost("/seen", async (ClaimsPrincipal user, MoneyWhatsNewService svc, CancellationToken ct) =>
        {
            var current = AppChangelog.CurrentMoneyVersion;
            if (current is not null) await svc.MarkSeenAsync(UserId(user), current, ct);
            return Results.NoContent();
        }).AddEndpointFilter<AntiforgeryFilter>();
    }

    internal static ChangelogResponse BuildChangelogResponse(
        IReadOnlyList<Release> releases, string currentVersion, string? currentMoneyVersion)
    {
        var projected = releases
            .Select(r => new ChangelogReleaseResponse(
                r.Version,
                r.Date?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                r.IsUnreleased,
                r.Changes.Select(c => new ChangelogItemResponse(c.Kind.ToString(), c.Headline, c.Detail, c.Finance)).ToList(),
                r.MoneyVersion,
                (r.Highlights ?? []).Select(h => new ChangelogHighlightResponse(h.Icon, h.Title, h.Line)).ToList()))
            .ToList();
        return new ChangelogResponse(currentVersion, currentMoneyVersion, projected);
    }
}
