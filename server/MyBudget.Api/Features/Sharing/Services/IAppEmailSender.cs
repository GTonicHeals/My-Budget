namespace MyBudget.Features.Sharing.Services;

/// <summary>
/// Generic application email sender for mail outside the Identity flow (budget invitations). Backed by
/// the same SMTP settings as the Identity sender when a host is configured; otherwise sending throws,
/// which the sharing service reports as <c>EmailDeliveryFailed</c> while keeping the invitation.
/// </summary>
public interface IAppEmailSender
{
    Task SendAsync(string toEmail, string subject, string htmlBody, string textBody, CancellationToken ct = default);
}
