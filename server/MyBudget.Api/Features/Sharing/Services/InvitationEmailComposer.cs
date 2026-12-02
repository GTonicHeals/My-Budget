using System.Net;
using System.Text;
using MyBudget.Features.Sharing.Domain;

namespace MyBudget.Features.Sharing.Services;

/// <summary>
/// Builds the HTML and plain-text bodies for the budget invitation email. Pure presentation: it produces
/// the content, the service still owns the send. The inviter's name is HTML-encoded into the markup;
/// the subject stays plain text.
/// </summary>
internal static class InvitationEmailComposer
{
    public readonly record struct EmailContent(string Subject, string Html, string Text);

    public static EmailContent BudgetInvite(string inviterDisplayName, BudgetRole grantedRole, string acceptUrl)
    {
        var safeInviter = WebUtility.HtmlEncode(inviterDisplayName);
        var roleWord = grantedRole == BudgetRole.Viewer ? "view" : "co-manage";
        var introHtml = $"{safeInviter} has invited you to {roleWord} their entire budget in My Budget.";
        var introText = $"{inviterDisplayName} has invited you to {roleWord} their entire budget in My Budget.";

        var html = new StringBuilder()
            .Append("<p>").Append(introHtml).Append("</p>")
            .Append($"<p><a href=\"{acceptUrl}\">Accept the invitation</a> &mdash; the link is valid for 7 days.</p>")
            .Append("<p>If the link doesn't work, paste this URL into your browser:</p>")
            .Append($"<p>{acceptUrl}</p>")
            .Append("<p>If you weren't expecting this, you can safely ignore the email.</p>")
            .ToString();
        var text = new StringBuilder()
            .AppendLine(introText)
            .AppendLine()
            .AppendLine("Accept the invitation (valid for 7 days):")
            .AppendLine(acceptUrl)
            .AppendLine()
            .AppendLine("If you weren't expecting this, you can safely ignore the email.")
            .ToString();
        return new EmailContent("You've been invited to share a budget", html, text);
    }
}
