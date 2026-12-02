using Microsoft.EntityFrameworkCore;
using MyBudget.Common;
using MyBudget.Data;
using MyBudget.Features.Budgeting.Domain;
using MyBudget.Features.Budgeting.Dtos;
using MyBudget.Features.Savings.Domain;

namespace MyBudget.Features.Budgeting.Services;

/// <summary>
/// Read/write reporting over Caps and transactions (planned vs actual per month). Every method takes the
/// already-resolved Budget owner's user id; in this slice that is always the caller.
/// </summary>
public sealed class BudgetingService(IDbContextFactory<AppDbContext> dbFactory, TimeProvider clock)
{
    // UTC calendar date: drives the current-month weekly view.
    private DateOnly Today => DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);

    /// <summary>
    /// Builds the spend-vs-Cap report for one month. Spend is aggregated server-side with SQL <c>SUM</c>
    /// over the integer minor-unit column, scoped to the month [first, firstOfNext) so neighbouring months
    /// never bleed in. Every non-archived category appears (spend defaults to 0); a category's limit is
    /// null when it has neither a Cap row nor a Default cap for that month.
    /// </summary>
    public async Task<IReadOnlyList<CategorySpendRow>> GetMonthlyReportAsync(
        string userId, int year, int month, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await BuildMonthlyReportAsync(db, userId, year, month, ct, today: Today);
    }

    /// <remarks>
    /// <paramref name="today"/> (the caller's clock date) switches on the weekly-view fields when it falls in
    /// the reported month; callers that don't pass it get rows without them.
    /// </remarks>
    internal static async Task<IReadOnlyList<CategorySpendRow>> BuildMonthlyReportAsync(
        AppDbContext db, string userId, int year, int month, CancellationToken ct, DateOnly? today = null)
    {
        var firstOfMonth = new DateOnly(year, month, 1);
        var firstOfNext = firstOfMonth.AddMonths(1);

        var allCategories = await db.Categories
            .Where(c => c.UserId == userId)
            .ToListAsync(ct);

        var spentByCategory = (await db.Transactions
                .Where(t => t.UserId == userId && t.Type == TransactionType.Standard
                            && t.Date >= firstOfMonth && t.Date < firstOfNext)
                .GroupBy(t => t.CategoryId)
                .Select(g => new { CategoryId = g.Key, SpentMinor = g.Sum(x => x.AmountMinor) })
                .ToListAsync(ct))
            .ToDictionary(x => x.CategoryId, x => x.SpentMinor);

        var budgets = await db.Budgets
            .Where(b => b.UserId == userId && b.Year == year && b.Month == month)
            .Select(b => new { b.CategoryId, b.LimitMinor, b.EnableCarryOver })
            .ToListAsync(ct);
        var budgetByCategory = budgets.ToDictionary(x => x.CategoryId);

        // Archiving must never erase history: an archived category still reports in any month
        // where it has spend or an explicit Cap row, and only disappears from months where it
        // was dormant. Active categories always report (so Caps can be set before first spend).
        var categories = allCategories
            .Where(c => !c.IsArchived
                        || spentByCategory.ContainsKey(c.Id)
                        || budgetByCategory.ContainsKey(c.Id))
            .ToList();

        // Effective template + Carry-over flag per category: an explicit row for this month wins;
        // otherwise the category's Default cap fills in, so a recurring Cap needn't be re-entered each month.
        (long? Template, bool Carry, bool FromDefault) Effective(Category c)
        {
            if (budgetByCategory.TryGetValue(c.Id, out var b))
                return (b.LimitMinor, b.EnableCarryOver, false);
            if (c.DefaultBudgetMinor > 0)
                return (c.DefaultBudgetMinor, c.DefaultBudgetCarryOver, true);
            return (null, false, false);
        }

        // Carry-over is only computed for the envelope (Carry-over) Caps; Default caps are passed so prior
        // months the user never set explicitly still accrue their standing allowance.
        var carryCategoryIds = categories
            .Where(c => { var e = Effective(c); return e.Template is not null && e.Carry; })
            .Select(c => c.Id)
            .ToList();
        var defaultByCategory = categories
            .Where(c => c.DefaultBudgetMinor > 0)
            .ToDictionary(c => c.Id, c => c.DefaultBudgetMinor);
        var defaultCarryByCategory = categories
            .Where(c => c.DefaultBudgetMinor > 0)
            .ToDictionary(c => c.Id, c => c.DefaultBudgetCarryOver);
        var carryOverByCategory = await ComputeCarryOverAsync(
            db, userId, year, month, firstOfMonth, carryCategoryIds, defaultByCategory, defaultCarryByCategory, ct);

        // Weekly view: only in the current month, only for opted-in expense categories.
        var isCurrentMonth = today is { } d && d.Year == year && d.Month == month;
        var window = isCurrentMonth ? WeeklyAllowance.WindowFor(today!.Value) : default;
        var weeklyIds = isCurrentMonth
            ? categories.Where(c => c.ShowWeekly && c.Kind == CategoryKind.Expense).Select(c => c.Id).ToList()
            : [];
        Dictionary<int, long> weekSpent = [], spentBeforeWeek = [];
        if (weeklyIds.Count > 0)
        {
            var rows = await db.Transactions
                .Where(t => t.UserId == userId && t.Type == TransactionType.Standard
                            && weeklyIds.Contains(t.CategoryId)
                            && t.Date >= firstOfMonth && t.Date <= window.End)
                .GroupBy(t => new { t.CategoryId, InWeek = t.Date >= window.Start })
                .Select(g => new { g.Key.CategoryId, g.Key.InWeek, Sum = g.Sum(x => x.AmountMinor) })
                .ToListAsync(ct);
            weekSpent = rows.Where(r => r.InWeek).ToDictionary(r => r.CategoryId, r => r.Sum);
            spentBeforeWeek = rows.Where(r => !r.InWeek).ToDictionary(r => r.CategoryId, r => r.Sum);
        }
        var daysInMonth = DateTime.DaysInMonth(year, month);

        return categories
            .Select(c =>
            {
                var e = Effective(c);
                var row = new CategorySpendRow(
                    c.Id,
                    c.Name,
                    c.Kind,
                    spentByCategory.GetValueOrDefault(c.Id),
                    e.Template,
                    CarryOverEnabled: e.Template is not null && e.Carry,
                    CarryOverMinor: carryOverByCategory.GetValueOrDefault(c.Id),
                    ColorHex: c.ColorHex,
                    DefaultBudgetMinor: c.DefaultBudgetMinor,
                    IsFromDefault: e.FromDefault,
                    ShowWeekly: c.ShowWeekly && c.Kind == CategoryKind.Expense,
                    WeekSpentMinor: weekSpent.GetValueOrDefault(c.Id));
                if (!weeklyIds.Contains(c.Id) || row.LimitMinor is not > 0)
                    return row;
                var cap = row.LimitMinor.Value;
                var before = spentBeforeWeek.GetValueOrDefault(c.Id);
                var allowance = WeeklyAllowance.AllowanceMinor(cap, before, today!.Value);
                return row with
                {
                    PerWeekMinor = WeeklyAllowance.PerWeekMinor(cap, daysInMonth),
                    WeekAllowanceMinor = allowance,
                    AheadOfPace = WeeklyAllowance.WeekAheadOfPace(row.WeekSpentMinor, allowance, today!.Value),
                    WeekStartLeftMinor = Math.Max(0, cap - before),
                    WeekStartDaysLeft = window.DaysToMonthEnd,
                };
            })
            .OrderBy(r => r.CategoryName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>
    /// Computes the signed envelope surplus (in minor units) per Carry-over category for the given
    /// month: the running balance of <em>each prior month's own allowance minus that month's spend</em>,
    /// from the category's first Cap row up to (not including) this month. A month's allowance is
    /// its explicitly stored Cap, or, for months the user never set explicitly, the category's
    /// Default cap (0 when there's none). A category with a Carry-over plan delegates to
    /// <see cref="CarryOverMath.PlanCarry"/>. A negative result (overspend) is returned as-is; the
    /// effective Cap is floored at 0 by <see cref="CategorySpendRow.LimitMinor"/>.
    /// </summary>
    private static async Task<Dictionary<int, long>> ComputeCarryOverAsync(
        AppDbContext db, string userId, int year, int month, DateOnly firstOfMonth,
        IReadOnlyList<int> carryCategoryIds, IReadOnlyDictionary<int, long> defaultByCategory,
        IReadOnlyDictionary<int, bool> defaultCarryByCategory, CancellationToken ct)
    {
        var result = new Dictionary<int, long>();
        if (carryCategoryIds.Count == 0)
            return result;

        var currentIndex = year * 12 + (month - 1);

        // Every Cap row for these categories: (category, monthIndex) → that month's actual Cap,
        // plus the earliest Cap month per category (the point the envelope started accruing).
        var budgetRows = await db.Budgets
            .Where(b => b.UserId == userId && carryCategoryIds.Contains(b.CategoryId))
            .Select(b => new { b.CategoryId, b.Year, b.Month, b.LimitMinor, b.EnableCarryOver })
            .ToListAsync(ct);
        var limitByCatIndex = budgetRows.ToDictionary(
            b => (b.CategoryId, Index: b.Year * 12 + (b.Month - 1)), b => b.LimitMinor);
        var carryFlagByCatIndex = budgetRows.ToDictionary(
            b => (b.CategoryId, Index: b.Year * 12 + (b.Month - 1)), b => b.EnableCarryOver);

        // Carry-over plans (with their picked months) for these categories.
        var plans = (await db.CarryOverPlans
                .Where(p => p.UserId == userId && carryCategoryIds.Contains(p.CategoryId))
                .Include(p => p.Months)
                .ToListAsync(ct))
            .ToDictionary(p => p.CategoryId);
        var startIndexByCategory = budgetRows
            .GroupBy(b => b.CategoryId)
            .ToDictionary(g => g.Key, g => g.Min(b => b.Year * 12 + (b.Month - 1)));

        // Standard-ledger spend before this month, bucketed per (category, monthIndex) in memory.
        var spendByCatIndex = (await db.Transactions
                .Where(t => t.UserId == userId && t.Type == TransactionType.Standard
                            && carryCategoryIds.Contains(t.CategoryId) && t.Date < firstOfMonth)
                .Select(t => new { t.CategoryId, t.Date, t.AmountMinor })
                .ToListAsync(ct))
            .GroupBy(t => (t.CategoryId, Index: t.Date.Year * 12 + (t.Date.Month - 1)))
            .ToDictionary(g => g.Key, g => g.Sum(x => x.AmountMinor));

        foreach (var categoryId in carryCategoryIds)
        {
            if (plans.TryGetValue(categoryId, out var plan))
            {
                var picks = plan.Months.ToDictionary(
                    m => m.Year * 12 + (m.Month - 1), m => m.Treatment);
                result[categoryId] = CarryOverMath.PlanCarry(
                    picks, plan.StartYear * 12 + (plan.StartMonth - 1), currentIndex,
                    defaultByCategory.GetValueOrDefault(categoryId),
                    defaultCarryByCategory.GetValueOrDefault(categoryId),
                    idx => new MonthFacts(
                        limitByCatIndex.TryGetValue((categoryId, idx), out var l) ? l : null,
                        carryFlagByCatIndex.TryGetValue((categoryId, idx), out var f) ? f : null,
                        spendByCatIndex.GetValueOrDefault((categoryId, idx))));
                continue;
            }
            if (!startIndexByCategory.TryGetValue(categoryId, out var startIndex))
                continue;                       // never explicitly capped → no envelope anchor
            if (startIndex >= currentIndex)
                continue;                       // first Cap is this month → nothing prior to roll

            var defaultMinor = defaultByCategory.GetValueOrDefault(categoryId);
            long carry = 0;
            for (var idx = startIndex; idx < currentIndex; idx++)
            {
                var allowance = limitByCatIndex.TryGetValue((categoryId, idx), out var lim) ? lim : defaultMinor;
                carry += allowance - spendByCatIndex.GetValueOrDefault((categoryId, idx));
            }
            result[categoryId] = carry;
        }
        return result;
    }

    /// <summary>
    /// Sets (or clears) the monthly Cap for one category. A non-positive limit removes any existing
    /// Cap row. Scoped to the owner: a category the user does not own is ignored.
    /// </summary>
    public async Task UpsertBudgetAsync(
        string userId, int categoryId, int year, int month, decimal limit,
        bool enableCarryOver = false, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);

        if (!await db.Categories.AnyAsync(c => c.Id == categoryId && c.UserId == userId, ct))
            return;

        var existing = await db.Budgets.FirstOrDefaultAsync(
            b => b.UserId == userId && b.CategoryId == categoryId && b.Year == year && b.Month == month, ct);

        var limitMinor = Money.ToMinor(limit);
        if (limitMinor <= 0)
        {
            if (existing is not null)
            {
                db.Budgets.Remove(existing);
                await db.SaveChangesAsync(ct);
            }
            return;
        }

        if (existing is null)
            db.Budgets.Add(new Budget
            {
                UserId = userId, CategoryId = categoryId, Year = year, Month = month,
                LimitMinor = limitMinor, EnableCarryOver = enableCarryOver,
            });
        else
        {
            existing.LimitMinor = limitMinor;
            existing.EnableCarryOver = enableCarryOver;
        }

        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Sets (or clears) a category's Default cap. A non-positive amount clears it (and its Carry-over
    /// flag). Owner-scoped: a category the user doesn't own is ignored.
    /// </summary>
    public async Task SetCategoryDefaultAsync(
        string userId, int categoryId, decimal amount, bool enableCarryOver = false, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var category = await db.Categories.FirstOrDefaultAsync(c => c.Id == categoryId && c.UserId == userId, ct);
        if (category is null)
            return;

        var minor = Money.ToMinor(amount);
        category.DefaultBudgetMinor = minor > 0 ? minor : 0;
        category.DefaultBudgetCarryOver = minor > 0 && enableCarryOver;
        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Fills <paramref name="year"/>/<paramref name="month"/> from the month before: every active expense
    /// category with an explicit Cap row last month and no Cap yet this month gets the same amount
    /// and Carry-over flag. A category already capped this month, by an explicit row or a Default cap,
    /// is never overwritten. Returns the number of Caps copied.
    /// </summary>
    public async Task<int> CopyPreviousMonthAsync(
        string userId, int year, int month, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);

        var prev = new DateOnly(year, month, 1).AddMonths(-1);
        // A Default cap already caps the category every month, so it's never a copy target.
        var activeExpenseIds = await db.Categories
            .Where(c => c.UserId == userId && c.Kind == CategoryKind.Expense && !c.IsArchived
                        && c.DefaultBudgetMinor <= 0)
            .Select(c => c.Id)
            .ToListAsync(ct);
        var alreadySet = (await db.Budgets
                .Where(b => b.UserId == userId && b.Year == year && b.Month == month)
                .Select(b => b.CategoryId)
                .ToListAsync(ct))
            .ToHashSet();
        var toCopy = await db.Budgets
            .Where(b => b.UserId == userId && b.Year == prev.Year && b.Month == prev.Month
                        && b.LimitMinor > 0 && activeExpenseIds.Contains(b.CategoryId))
            .ToListAsync(ct);

        var copied = 0;
        foreach (var b in toCopy.Where(b => !alreadySet.Contains(b.CategoryId)))
        {
            db.Budgets.Add(new Budget
            {
                UserId = userId, CategoryId = b.CategoryId, Year = year, Month = month,
                LimitMinor = b.LimitMinor, EnableCarryOver = b.EnableCarryOver,
            });
            copied++;
        }
        await db.SaveChangesAsync(ct);
        return copied;
    }

    /// <summary>
    /// Lifetime income and expense totals over standard transactions; Transfer rows are excluded.
    /// </summary>
    public async Task<LifetimeTotals> GetLifetimeTotalsAsync(string userId, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);

        var rows = await db.Transactions
            .Where(t => t.UserId == userId && t.Type == TransactionType.Standard)
            .GroupBy(t => t.Category.Kind)
            .Select(g => new { Kind = g.Key, TotalMinor = g.Sum(x => x.AmountMinor) })
            .ToListAsync(ct);

        var income = rows.FirstOrDefault(r => r.Kind == CategoryKind.Income)?.TotalMinor ?? 0L;
        var expense = rows.FirstOrDefault(r => r.Kind == CategoryKind.Expense)?.TotalMinor ?? 0L;
        return new LifetimeTotals(income, expense);
    }

    /// <summary>
    /// Net cash moved from Checking into savings goals, signed (positive = net outflow from Checking).
    /// Only <see cref="SavingsContributionSource.IncomeAllocation"/> rows count: the user deliberately routed
    /// income (or Checking) into a goal. Everything else is excluded: a manual deposit is treated as external
    /// money, a paycheck allocation never sat in Checking (the recurring generator already reduced the income
    /// row), and a goal-to-goal transfer or reconcile has no Checking-side effect.
    /// </summary>
    public async Task<long> GetNetTransfersToSavingsMinorAsync(string userId, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);

        return await db.SavingsContributions
            .Where(c => c.UserId == userId && c.Source == SavingsContributionSource.IncomeAllocation)
            .SumAsync(c => (long?)c.AmountMinor, ct) ?? 0L;
    }

    /// <summary>
    /// The components behind the Checking balance (lifetime income, lifetime expense, net cash moved into
    /// savings). The single source of truth for "income minus expense minus net to savings".
    /// </summary>
    public async Task<CheckingBreakdown> GetCheckingBreakdownAsync(string userId, CancellationToken ct = default)
    {
        var totals = await GetLifetimeTotalsAsync(userId, ct);
        var netToSavings = await GetNetTransfersToSavingsMinorAsync(userId, ct);
        return new CheckingBreakdown(totals.IncomeMinor, totals.ExpenseMinor, netToSavings);
    }

    /// <summary>The Checking (spendable) balance in minor units; may be negative when overdrawn.</summary>
    public async Task<long> GetCheckingBalanceMinorAsync(string userId, CancellationToken ct = default)
        => (await GetCheckingBreakdownAsync(userId, ct)).CheckingMinor;

    /// <summary>
    /// The Budget owners this user may view. Sharing doesn't exist yet, so this is always the user
    /// themself, labelled by display name, else the email's local part (never a full address), else "Me".
    /// </summary>
    public async Task<IReadOnlyList<BudgetOwnerOption>> GetViewableBudgetOwnersAsync(
        string viewerUserId, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var self = await db.Users
            .Where(u => u.Id == viewerUserId)
            .Select(u => new { u.Email, u.DisplayName })
            .FirstOrDefaultAsync(ct);
        return [new BudgetOwnerOption(viewerUserId, OwnerLabel(self?.DisplayName, self?.Email, "Me"), IsSelf: true, CanEdit: true)];
    }

    private static string OwnerLabel(string? displayName, string? email, string fallback)
    {
        if (!string.IsNullOrWhiteSpace(displayName)) return displayName.Trim();
        if (!string.IsNullOrWhiteSpace(email))
        {
            var at = email.IndexOf('@');
            var local = at > 0 ? email[..at] : (at < 0 ? email : "");
            if (!string.IsNullOrWhiteSpace(local)) return local.Trim();
        }
        return fallback;
    }
}
