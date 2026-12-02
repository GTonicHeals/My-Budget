using MyBudget.Features.Sharing.Services;

namespace MyBudget.Components.Account;

/// <summary>
/// The <see cref="IAppEmailSender"/> used when no SMTP host is configured. It cannot deliver anything, so it
/// throws; the sharing service keeps the invitation and reports <c>EmailDeliveryFailed</c> so the UI can
/// say "check SMTP" instead of pretending the mail went out. The message carries no mail content.
/// </summary>
internal sealed class UnconfiguredAppEmailSender : IAppEmailSender
{
    public Task SendAsync(string toEmail, string subject, string htmlBody, string textBody, CancellationToken ct = default) =>
        throw new InvalidOperationException("Email:Smtp:Host is not configured; the email was not sent.");
}
