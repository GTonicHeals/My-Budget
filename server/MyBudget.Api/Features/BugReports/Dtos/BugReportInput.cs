using MyBudget.Features.BugReports.Domain;

namespace MyBudget.Features.BugReports.Dtos;

/// <summary>
/// Input for filing a new bug report. The service enforces length caps and trims whitespace before persisting.
/// </summary>
public sealed record BugReportInput(
    string Title,
    string Description,
    BugReportSeverity Severity,
    string? Page);
