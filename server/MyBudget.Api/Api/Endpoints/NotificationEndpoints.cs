using System.Security.Claims;
using MyBudget.Features.Sharing.Services;

namespace MyBudget.Api;

public static partial class ApiEndpoints
{
    // Joint budget notification feed. The recipient is always the caller from the principal; the POST is
    // antiforgery-validated. Text is server-built and never contains an email.
    private static void MapNotifications(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/notifications");

        g.MapGet("", async (ClaimsPrincipal user, BudgetNotificationService svc, CancellationToken ct, int? take) =>
        {
            var feed = await svc.GetAsync(UserId(user), take ?? 50, ct);
            return Results.Ok(new NotificationsResponse(feed.Unread,
                feed.Items.Select(i => new NotificationDto(i.Id, i.Kind.ToString(), i.Text, i.CreatedAt, i.Read)).ToList()));
        });

        g.MapPost("/read", async (MarkNotificationsReadRequest? req, ClaimsPrincipal user,
            BudgetNotificationService svc, CancellationToken ct) =>
        {
            await svc.MarkReadAsync(UserId(user), req?.Ids, ct);
            return Results.NoContent();
        }).AddEndpointFilter<AntiforgeryFilter>();
    }
}
