using Microsoft.Extensions.Logging;
using MyBudget.Features.Sharing.Services;

namespace MyBudget.Tests.Infrastructure;

/// <summary>A hand-rolled <see cref="IUserLookup"/>: an in-memory map by id plus a case-insensitive email index.</summary>
internal sealed class FakeUserLookup(params (string Id, string Email)[] users) : IUserLookup
{
    private readonly Dictionary<string, UserSummary> _byId = users.ToDictionary(u => u.Id, u => new UserSummary(u.Id, u.Email));
    private readonly Dictionary<string, UserSummary> _byEmail = users.ToDictionary(
        u => u.Email, u => new UserSummary(u.Id, u.Email), StringComparer.OrdinalIgnoreCase);

    public Task<UserSummary?> FindByIdAsync(string userId, CancellationToken ct = default) =>
        Task.FromResult(_byId.TryGetValue(userId, out var u) ? u : null);

    public Task<UserSummary?> FindByEmailAsync(string email, CancellationToken ct = default) =>
        Task.FromResult(_byEmail.TryGetValue(email, out var u) ? u : null);
}

/// <summary>Records every mail sent; can be told to fail like an unreachable relay.</summary>
internal sealed class FakeEmailSender : IAppEmailSender
{
    public List<(string To, string Subject, string Body)> Sent { get; } = [];
    public bool Fail { get; set; }

    public Task SendAsync(string toEmail, string subject, string htmlBody, string textBody, CancellationToken ct = default)
    {
        if (Fail)
            throw new InvalidOperationException("relay unreachable");
        Sent.Add((toEmail, subject, htmlBody));
        return Task.CompletedTask;
    }

    /// <summary>Pulls the raw token out of the accept URL in a mail body (the service URL-encodes it).</summary>
    public static string ExtractToken(string body)
    {
        const string marker = "token=";
        var i = body.IndexOf(marker, StringComparison.Ordinal);
        if (i < 0)
            throw new InvalidOperationException("The invitation email must include the token in the URL.");
        var rest = body[(i + marker.Length)..];
        var end = rest.IndexOfAny(['"', '\n', ' ', '<']);
        return Uri.UnescapeDataString(end < 0 ? rest : rest[..end]);
    }
}

/// <summary>Collects every formatted log message and exception text, to assert nothing secret is logged.</summary>
internal sealed class CapturingLogger<T> : ILogger<T>
{
    public List<string> Lines { get; } = [];

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
        Func<TState, Exception?, string> formatter) =>
        Lines.Add(formatter(state, exception) + " " + exception);
}
