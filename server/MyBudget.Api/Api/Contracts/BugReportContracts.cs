using MyBudget.Features.BugReports.Domain;

namespace MyBudget.Api;

// Wire contract for bug reports; must match BugReport and BugReportInput in src/api/types.ts.
// Severity and Status serialize as their enum names. The client never supplies status or app version.

public sealed record BugReportResponse(
    int Id, string Title, string Description, BugReportSeverity Severity, BugReportStatus Status,
    string? Page, string? AppVersion, DateTimeOffset CreatedAt);

public sealed record CreateBugReportRequest(string? Title, string? Description, BugReportSeverity Severity, string? Page);
