namespace MyBudget.Api;

// Wire contract for What's new; must match Changelog* and MoneyWhatsNew in src/api/types.ts.

public sealed record ChangelogItemResponse(string Kind, string Headline, string? Detail, bool Finance);

public sealed record ChangelogHighlightResponse(string Icon, string Title, string Line);

public sealed record ChangelogReleaseResponse(
    string Version, string? Date, bool IsUnreleased, IReadOnlyList<ChangelogItemResponse> Changes,
    string? MoneyVersion, IReadOnlyList<ChangelogHighlightResponse> Highlights);

public sealed record ChangelogResponse(
    string CurrentVersion, string? CurrentMoneyVersion, IReadOnlyList<ChangelogReleaseResponse> Releases);

public sealed record MoneyWhatsNewResponse(string? CurrentVersion, bool Seen);
