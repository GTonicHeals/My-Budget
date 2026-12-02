using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MyBudget.Features.Versioning;

/// <summary>How a change is classified on the What's new page.</summary>
public enum ChangeKind { Added, Changed, Fixed, Removed }

/// <summary>One line item in a release. <c>Finance</c> marks items shown in the app's What's new.</summary>
public sealed record ChangeItem(ChangeKind Kind, string Headline, string? Detail = null, bool Finance = false);

/// <summary>One launch-card row. <c>Icon</c> is a key the frontend maps to an icon (unknown keys fall back to a sparkle).</summary>
public sealed record MoneyHighlight(string Icon, string Title, string Line);

/// <summary>One released (or in-progress) version. A release with no date is unreleased.</summary>
public sealed record Release(string Version, DateOnly? Date, IReadOnlyList<ChangeItem> Changes,
    string? MoneyVersion = null, IReadOnlyList<MoneyHighlight>? Highlights = null)
{
    public bool IsUnreleased => Date is null;
}

/// <summary>
/// The app's change history, newest first, loaded once from the embedded <c>changelog.json</c>.
/// To cut a release, give the top entry a date and add a new unreleased entry above it.
/// </summary>
public static class AppChangelog
{
    public static readonly IReadOnlyList<Release> Releases = Load();

    /// <summary>The newest dated release, else the top entry.</summary>
    public static string CurrentVersion =>
        Releases.FirstOrDefault(r => !r.IsUnreleased)?.Version ?? Releases[0].Version;

    /// <summary>The newest dated release that carries a money version.</summary>
    public static string? CurrentMoneyVersion => CurrentMoneyVersionOf(Releases);

    public static string? CurrentMoneyVersionOf(IReadOnlyList<Release> releases) =>
        releases.FirstOrDefault(r => !r.IsUnreleased && r.MoneyVersion is not null)?.MoneyVersion;

    internal static IReadOnlyList<Release> Parse(string json) =>
        JsonSerializer.Deserialize<List<Release>>(json, new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true,
            Converters = { new JsonStringEnumConverter() },
        }) ?? throw new InvalidOperationException("changelog.json is empty.");

    private static IReadOnlyList<Release> Load()
    {
        using var stream = typeof(AppChangelog).Assembly.GetManifestResourceStream("changelog.json")
            ?? throw new InvalidOperationException("changelog.json is not embedded.");
        using var reader = new StreamReader(stream);
        return Parse(reader.ReadToEnd());
    }
}
