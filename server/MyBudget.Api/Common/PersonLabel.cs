namespace MyBudget.Common;

/// <summary>How a person is named to other users: never a full email address.</summary>
public static class PersonLabel
{
    /// <summary>The display name, else the email's local part, else <paramref name="fallback"/>.</summary>
    public static string SafeName(string? displayName, string? email, string fallback)
    {
        if (!string.IsNullOrWhiteSpace(displayName)) return displayName.Trim();
        if (!string.IsNullOrWhiteSpace(email))
        {
            var at = email.IndexOf('@');
            var local = at > 0 ? email[..at] : (at < 0 ? email : "");
            if (!string.IsNullOrWhiteSpace(local)) return local.Trim();
        }
        return fallback;
    }
}
