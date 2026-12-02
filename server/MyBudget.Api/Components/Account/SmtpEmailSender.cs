using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;
using MimeKit;
using MyBudget.Data;
using MyBudget.Features.Sharing.Services;

namespace MyBudget.Components.Account
{
    /// <summary>
    /// Sends Identity confirmation / password-reset emails over SMTP via MailKit (STARTTLS on port 587
    /// by default). Registered only when <c>Email:Smtp:Host</c> is set; otherwise
    /// <see cref="IdentityNoOpEmailSender"/> is used so the app starts without a mail relay.
    /// Credentials belong in user-secrets or environment variables, never in <c>appsettings.json</c>.
    /// </summary>
    internal sealed class SmtpEmailSender(IOptions<EmailOptions> options, ILogger<SmtpEmailSender> logger)
        : IEmailSender<AppUser>, IAppEmailSender
    {
        // 30 s gives a cold Gmail connection room to deliver its SMTP banner + STARTTLS handshake
        // even when the source IP is being rate-limited (a short timeout can trip on a slow banner
        // before AUTH is attempted). Still well under the HTTP request
        // timeout, so a genuinely misconfigured relay still surfaces as an error rather than hanging.
        private const int SmtpTimeoutMs = 30_000;

        private readonly EmailOptions _options = options.Value;

        public Task SendConfirmationLinkAsync(AppUser user, string email, string confirmationLink) =>
            SendAsync(email, "Confirm your email",
                htmlBody: $"<p>Please confirm your account by <a href=\"{confirmationLink}\">clicking here</a>.</p>" +
                          "<p>If the link doesn't work, paste this URL into your browser:</p>" +
                          $"<p>{confirmationLink}</p>",
                textBody: $"Please confirm your account by visiting:\n\n{confirmationLink}");

        public Task SendPasswordResetLinkAsync(AppUser user, string email, string resetLink) =>
            SendAsync(email, "Reset your password",
                htmlBody: $"<p>Reset your password by <a href=\"{resetLink}\">clicking here</a>.</p>" +
                          "<p>If you didn't request this, you can safely ignore this email.</p>",
                textBody: $"Reset your password by visiting:\n\n{resetLink}\n\n" +
                          "If you didn't request this, you can safely ignore this email.");

        public Task SendPasswordResetCodeAsync(AppUser user, string email, string resetCode) =>
            SendAsync(email, "Reset your password",
                htmlBody: $"<p>Use the following code to reset your password:</p><p><b>{resetCode}</b></p>",
                textBody: $"Use the following code to reset your password:\n\n{resetCode}");

        // IAppEmailSender: the generic send used by non-Identity flows (budget invitations), over the same
        // transport so credentials and the from-address stay in one place.
        public Task SendAsync(string toEmail, string subject, string htmlBody, string textBody, CancellationToken ct = default) =>
            SendAsync(toEmail, subject, htmlBody, textBody);

        private async Task SendAsync(string to, string subject, string htmlBody, string textBody)
        {
            var host = _options.Host ?? throw new InvalidOperationException("Email:Smtp:Host is not configured.");

            var message = new MimeMessage();
            message.From.Add(new MailboxAddress(_options.FromName, _options.FromAddress));
            message.To.Add(MailboxAddress.Parse(to));
            message.Subject = subject;
            message.Body = new BodyBuilder { HtmlBody = htmlBody, TextBody = textBody }.ToMessageBody();

            using var client = new SmtpClient { Timeout = SmtpTimeoutMs };
            // STARTTLS is the Gmail-correct mode on port 587. SslOnConnect is for legacy port 465.
            var secureOptions = _options.UseStartTls ? SecureSocketOptions.StartTls : SecureSocketOptions.Auto;

            try
            {
                await client.ConnectAsync(host, _options.Port, secureOptions);
                if (!string.IsNullOrEmpty(_options.Username))
                    await client.AuthenticateAsync(_options.Username, _options.Password ?? string.Empty);
                await client.SendAsync(message);
            }
            catch (AuthenticationException ex)
            {
                // Distinct branch: credentials reached the server but were rejected. Almost always
                // means Gmail is refusing a plain account password instead of an App Password,
                // or 2-Step Verification isn't enabled on the account.
                logger.LogError(ex,
                    "SMTP authentication failed for {Host}:{Port} as {Username}. " +
                    "If using Gmail, ensure 2-Step Verification is on and the password is a 16-character App Password.",
                    host, _options.Port, _options.Username);
                throw;
            }
            catch (SmtpCommandException ex)
            {
                // Protocol-level failure (mailbox unavailable, message rejected by policy, etc.).
                // Status code + recipient go to logs; the body content is never logged.
                logger.LogError(ex,
                    "SMTP command failed sending '{Subject}' to {Recipient}: {StatusCode} {ErrorCode}",
                    subject, to, ex.StatusCode, ex.ErrorCode);
                throw;
            }
            catch (Exception ex) when (ex is SmtpProtocolException or System.Net.Sockets.SocketException or TimeoutException)
            {
                // Network-level failure (DNS, TCP, TLS handshake, idle timeout). Worth surfacing
                // separately because the fix is operational (network/firewall) rather than auth.
                logger.LogError(ex,
                    "SMTP transport failure connecting to {Host}:{Port} while sending '{Subject}' to {Recipient}.",
                    host, _options.Port, subject, to);
                throw;
            }
            finally
            {
                if (client.IsConnected)
                    await client.DisconnectAsync(true);
            }

            // Success is routine: no recipient address in the log (it may not even be a user's).
            logger.LogInformation("Sent '{Subject}' email.", subject);
        }
    }
}
