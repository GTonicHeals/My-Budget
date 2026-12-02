using Microsoft.EntityFrameworkCore;
using MyBudget.Data;
using MyBudget.Features.Budgeting.Domain;
using MyBudget.Features.Budgeting.Dtos;

namespace MyBudget.Features.Budgeting.Services;

/// <summary>
/// The Dashboard's month of conventional budgeting: per-category Cap vs spend (grouped into
/// Essentials/Lifestyle/Goals), income, left-to-spend and net. Cap figures come from the same
/// projection the Budgets page uses (<see cref="BudgetingService.BuildMonthlyReportAsync"/>: explicit
/// month Cap, else the Default cap, plus Carry-over), so the two views can never disagree. Read-only.
/// Callers pass the already-resolved Budget owner's user id; a fresh short-lived context is created
/// per operation via the factory.
/// </summary>
public sealed class BudgetMonthService(IDbContextFactory<AppDbContext> dbFactory)
{
    public async Task<BudgetMonth> GetMonthAsync(string userId, int year, int month, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);

        var report = await BudgetingService.BuildMonthlyReportAsync(db, userId, year, month, ct);
        var groupById = (await db.Categories.Where(c => c.UserId == userId).ToListAsync(ct))
            .ToDictionary(c => c.Id, c => c.Group);

        // Income = inflow recorded against income categories this month (their "spend" is income).
        var incomeMinor = report.Where(r => r.Kind == CategoryKind.Income).Sum(r => r.SpentMinor);

        var groups = report
            .Where(r => r.Kind == CategoryKind.Expense)
            .Select(r => new BudgetMonthRow(
                r.CategoryId, r.CategoryName, groupById.GetValueOrDefault(r.CategoryId), r.ColorHex,
                r.TemplateLimitMinor ?? 0, r.CarryOverEnabled, r.CarryOverEnabled ? r.CarryOverMinor : 0,
                r.IsFromDefault, r.SpentMinor))
            .GroupBy(r => r.Group)
            .OrderBy(g => g.Key)
            .Select(g => new BudgetMonthGroup(
                g.Key, g.OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase).ToList()))
            .ToList();

        // Upcoming income needs recurring transactions, which arrive in a later slice.
        return new BudgetMonth(year, month, incomeMinor, 0, groups);
    }
}
