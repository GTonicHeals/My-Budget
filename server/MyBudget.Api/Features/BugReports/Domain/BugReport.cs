using MyBudget.Data;

namespace MyBudget.Features.BugReports.Domain;

/// <summary>
/// A user-submitted bug report. Owner-scoped: the reporter can list and delete their own reports.
/// <see cref="Page"/> and <see cref="AppVersion"/> are snapshots taken at submit time so a report stays
/// interpretable after the user navigates away or the app version changes.
/// </summary>
public sealed class BugReport
{
    public const int TitleMaxLength = 140;
    public const int DescriptionMaxLength = 4000;
    public const int PageMaxLength = 200;
    public const int AppVersionMaxLength = 40;

    public int Id { get; set; }
    public string UserId { get; set; } = default!;

    public string Title { get; set; } = default!;
    public string Description { get; set; } = default!;

    public BugReportSeverity Severity { get; set; } = BugReportSeverity.Medium;
    public BugReportStatus Status { get; set; } = BugReportStatus.Open;

    /// <summary>Route the user was on when they filed the report (e.g. "/savings").</summary>
    public string? Page { get; set; }

    /// <summary>App version label at submit time.</summary>
    public string? AppVersion { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }

    public AppUser User { get; set; } = default!;
}

/// <summary>Reporter-assigned urgency.</summary>
public enum BugReportSeverity
{
    Low = 0,
    Medium = 1,
    High = 2,
}

/// <summary>Lifecycle state. Created as <see cref="Open"/>; everything else is admin-driven.</summary>
public enum BugReportStatus
{
    Open = 0,
    Triaged = 1,
    InProgress = 2,
    Fixed = 3,
    WontFix = 4,
}
