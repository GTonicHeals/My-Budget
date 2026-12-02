namespace MyBudget.Components.Account;

/// <summary>
/// SMTP settings bound from the <c>Email:Smtp</c> configuration section. Setting <see cref="Host"/>
/// turns on the real <see cref="SmtpEmailSender"/> and makes Identity require a confirmed email before
/// sign-in; leave it unset and the app runs without mail (<see cref="IdentityNoOpEmailSender"/>).
/// <para>
/// <see cref="Username"/> and <see cref="Password"/> are secrets: supply them through
/// <c>dotnet user-secrets</c> or environment variables, never <c>appsettings.json</c>.
/// </para>
/// </summary>
public sealed class EmailOptions
{
    public const string SectionName = "Email:Smtp";

    public string? Host { get; set; }
    public int Port { get; set; } = 587;
    public bool UseStartTls { get; set; } = true;
    public string? Username { get; set; }
    public string? Password { get; set; }
    public string FromAddress { get; set; } = "no-reply@example.invalid";
    public string FromName { get; set; } = "My Budget";
}
