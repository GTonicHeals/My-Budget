using Microsoft.AspNetCore.Identity;
using MyBudget.Data;

namespace MyBudget.Components.Account;

/// <summary>
/// Default sender when no SMTP host is configured: delivers nothing. Without mail, accounts are not
/// required to confirm their email (see Program.cs), and RegisterConfirmation shows the confirmation
/// link on screen when this sender is in use.
/// </summary>
internal sealed class IdentityNoOpEmailSender : IEmailSender<AppUser>
{
    public Task SendConfirmationLinkAsync(AppUser user, string email, string confirmationLink) => Task.CompletedTask;

    public Task SendPasswordResetLinkAsync(AppUser user, string email, string resetLink) => Task.CompletedTask;

    public Task SendPasswordResetCodeAsync(AppUser user, string email, string resetCode) => Task.CompletedTask;
}
