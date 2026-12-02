using Microsoft.EntityFrameworkCore;
using MyBudget.Data;
using MyBudget.Features.Budgeting.Domain;
using MyBudget.Features.Budgeting.Dtos;
using MyBudget.Features.Sharing.Services;

namespace MyBudget.Features.Budgeting.Services;

/// <summary>
/// The Dashboard's month of conventional budgeting: per-category Cap vs spend (grouped into
/// Essentials/Lifestyle/Goals), income, left-to-spend and net. Cap figures come from the same
/// projection the Budgets page uses (<see cref="BudgetingService.BuildMonthlyReportAsync"/>: explicit
/// month Cap, else the Default cap, plus Carry-over), so the two views can never disagree. Read-only.
/// Callers pass the already-resolved Budget owner's user id (<see cref="GetMonthForViewerAsync"/> also gates
/// on the viewer's share); a fresh short-lived context is created per operation via the factory.
/// </summary>
public sealed class BudgetMonthService(IDbContextFactory<AppDbContext> dbFactory)
{
    public async Task<BudgetMonth> GetMonthAsync(string userId, int year, int month, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await BuildMonthAsync(db, userId, year, month, ct);
    }

    /// <summary>
    /// Viewer-aware month: the owner, or any <see cref="Sharing.Domain.BudgetShare"/> member of the owner, reads
    /// the owner's month. An empty month otherwise, so a stranger's budget is never surfaced by passing an
    /// arbitrary owner id.
    /// </summary>
    public async Task<BudgetMonth> GetMonthForViewerAsync(
        string viewerUserId, string ownerUserId, int year, int month, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        if (await LedgerAccessCheck.GetAsync(db, viewerUserId, ownerUserId, ct) == LedgerAccess.None)
            return BudgetMonth.Empty(year, month);
        return await BuildMonthAsync(db, ownerUserId, year, month, ct);
    }

    private static async Task<BudgetMonth> BuildMonthAsync(
        AppDbContext db, string userId, int year, int month, CancellationToken ct)
    {
        var firstOfMonth = new DateOnly(year, month, 1);
        var firstOfNext = firstOfMonth.AddMonths(1);

        var report = await BudgetingService.BuildMonthlyReportAsync(db, userId, year, month, ct);
        var categories = await db.Categories.Where(c => c.UserId == userId).ToListAsync(ct);
        var groupById = categories.ToDictionary(c => c.Id, c => c.Group);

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

        var upcomingIncomeMinor = await ProjectUpcomingIncomeAsync(
            db, userId, categories, firstOfMonth, firstOfNext, ct);

        return new BudgetMonth(year, month, incomeMinor, upcomingIncomeMinor, groups);
    }

    // Defensive cap so a misconfigured schedule (e.g. far-past next-due date) can never loop forever.
    private const int MaxProjectedStepsPerProfile = RecurringTransactionService.MaxCatchUpPerProfile;

    /// <summary>
    /// Income still scheduled to land inside the month: for each active recurring item on an income
    /// category, walks the schedule from <c>NextDueDate</c> and sums the occurrences that fall in
    /// [firstOfMonth, firstOfNext). Occurrences already generated are ordinary transactions (counted in the
    /// month's income) and <c>NextDueDate</c> always sits past the last generated one, so posted and
    /// projected income never double-count. Any month can be projected: a month whose items have all been
    /// generated yields 0, a future month yields its scheduled occurrences. Archived income categories are
    /// included, because generation still posts into them. Each occurrence is projected at what
    /// generation will post to the ledger: the amount minus the savings-goal allocation and the flat debt payoff
    /// (clamped to the debt's remaining balance, which runs down across the walked occurrences). An archived goal
    /// or debt receives nothing, as in generation.
    /// </summary>
    private static async Task<long> ProjectUpcomingIncomeAsync(
        AppDbContext db, string userId, IReadOnlyList<Category> categories,
        DateOnly firstOfMonth, DateOnly firstOfNext, CancellationToken ct)
    {
        var incomeCategoryIds = categories
            .Where(c => c.Kind == CategoryKind.Income)
            .Select(c => c.Id)
            .ToHashSet();
        if (incomeCategoryIds.Count == 0)
            return 0;

        var items = await db.RecurringTransactions
            .Where(r => r.UserId == userId && r.IsActive && r.NextDueDate < firstOfNext
                        && incomeCategoryIds.Contains(r.CategoryId))
            .Include(r => r.SavingsAccount)
            .Include(r => r.Debt)
            .ToListAsync(ct);

        long upcomingMinor = 0;
        // Items can share one debt, so its remaining balance runs down across all of them.
        var debtRemaining = new Dictionary<int, long>();
        foreach (var item in items)
        {
            var due = item.NextDueDate;
            var goal = item.SavingsAccount is { IsArchived: false } ? item.SavingsAccount : null;
            var debt = item.Debt is { IsArchived: false } ? item.Debt : null;
            var guard = 0;
            while (due < firstOfNext && guard++ < MaxProjectedStepsPerProfile)
            {
                // Steps before the month belong to earlier months (they'll generate there).
                if (due >= firstOfMonth)
                {
                    var spendable = item.AmountMinor - (goal is null ? 0 : item.ComputeAllocationMinor(item.AmountMinor));
                    if (spendable > 0 && debt is not null && item.DebtAllocationAmountMinor is { } debtFlat && debtFlat > 0)
                    {
                        var remaining = debtRemaining.TryGetValue(debt.Id, out var r) ? r : debt.CurrentBalanceMinor;
                        var payment = Math.Clamp(debtFlat, 0, Math.Min(spendable, remaining));
                        spendable -= payment;
                        debtRemaining[debt.Id] = remaining - payment;
                    }
                    if (spendable > 0)
                        upcomingMinor += spendable;
                }
                due = RecurringTransaction.NextAfter(due, item.Frequency, item.StartDate);
            }
        }
        return upcomingMinor;
    }
}
