using Microsoft.EntityFrameworkCore;
using MyBudget.Data;
using MyBudget.Features.BugReports.Domain;
using MyBudget.Features.BugReports.Dtos;

namespace MyBudget.Features.BugReports.Services;

/// <summary>
/// Owner-scoped CRUD for user-submitted bug reports. The reporter can list and delete their own reports;
/// <see cref="BugReport.Status"/> changes are intentionally not exposed (triage happens out of band).
/// A short-lived context is created per operation via the factory.
/// </summary>
public sealed class BugReportService(IDbContextFactory<AppDbContext> dbFactory, TimeProvider clock)
{
    /// <summary>The reports the user filed, newest first.</summary>
    public async Task<List<BugReport>> GetMineAsync(string userId, CancellationToken ct = default)
    {
        // Ordering by Id (autoincrement) is newest-first by insert time and avoids SQLite's
        // "ORDER BY DateTimeOffset not supported" path.
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.BugReports
            .Where(r => r.UserId == userId)
            .OrderByDescending(r => r.Id)
            .ToListAsync(ct);
    }

    /// <summary>A single report the user owns, or null if it's not theirs or doesn't exist.</summary>
    public async Task<BugReport?> GetAsync(string userId, int id, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.BugReports.FirstOrDefaultAsync(r => r.Id == id && r.UserId == userId, ct);
    }

    /// <summary>
    /// Persist a new report under the acting user. Whitespace is trimmed and fields are capped to the
    /// declared max lengths. Throws <see cref="ArgumentException"/> on a missing title or description.
    /// </summary>
    public async Task<BugReport> CreateAsync(string userId, BugReportInput input, string? appVersion = null,
        CancellationToken ct = default)
    {
        var title = (input.Title ?? string.Empty).Trim();
        var description = (input.Description ?? string.Empty).Trim();
        if (title.Length == 0)
            throw new ArgumentException("Title is required.", nameof(input));
        if (description.Length == 0)
            throw new ArgumentException("Description is required.", nameof(input));

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var now = clock.GetUtcNow();
        var entity = new BugReport
        {
            UserId = userId,
            Title = Cap(title, BugReport.TitleMaxLength)!,
            Description = Cap(description, BugReport.DescriptionMaxLength)!,
            Severity = input.Severity,
            Status = BugReportStatus.Open,
            Page = Cap(input.Page?.Trim(), BugReport.PageMaxLength),
            AppVersion = Cap(appVersion?.Trim(), BugReport.AppVersionMaxLength),
            CreatedAt = now,
            UpdatedAt = now,
        };
        db.BugReports.Add(entity);
        await db.SaveChangesAsync(ct);
        return entity;
    }

    /// <summary>Delete one of the reporter's own reports. Returns false if it isn't theirs or doesn't exist.</summary>
    public async Task<bool> DeleteMineAsync(string userId, int id, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var entity = await db.BugReports.FirstOrDefaultAsync(r => r.Id == id && r.UserId == userId, ct);
        if (entity is null)
            return false;

        db.BugReports.Remove(entity);
        await db.SaveChangesAsync(ct);
        return true;
    }

    private static string? Cap(string? value, int max) =>
        value is null || value.Length <= max ? value : value[..max];
}
