using Microsoft.EntityFrameworkCore;
using MyBudget.Common;
using MyBudget.Data;
using MyBudget.Features.Budgeting.Domain;
using MyBudget.Features.Budgeting.Dtos;
using MyBudget.Features.Sharing.Domain;
using MyBudget.Features.Sharing.Services;

namespace MyBudget.Features.Budgeting.Services;

/// <summary>Carry-over history picker backend: month history, the picker's prefill, and saving a plan.</summary>
public sealed class CarryOverPlanService(
    IDbContextFactory<AppDbContext> dbFactory, IBudgetNotificationWriter? notifications = null)
{
    private const int PageMonths = 12;

    private static int Idx(int year, int month) => year * 12 + (month - 1);
    private static YearMonth Ym(int idx) => new(idx / 12, idx % 12 + 1);

    private sealed record BudgetRow(long LimitMinor, bool Carry);

    /// <summary>
    /// History for the picker, read by the owner or any share member. Null when the viewer can't read the
    /// owner's budget or the category isn't the owner's.
    /// </summary>
    public async Task<CarryHistory?> GetHistoryForOwnerAsync(
        string viewerUserId, string ownerUserId, int categoryId, int year, int month, YearMonth? before,
        CancellationToken ct = default)
    {
        if (!await HasAccessAsync(viewerUserId, ownerUserId, LedgerAccess.Read, ct))
            return null;
        return await GetHistoryAsync(ownerUserId, categoryId, year, month, before, ct);
    }

    /// <summary>
    /// Saves the plan and turns Carry-over on for the viewed month. False when the editor lacks write access
    /// (owner or Editor/Owner share); throws <see cref="CarryPlanException"/> on invalid input.
    /// </summary>
    public async Task<bool> SaveForOwnerAsync(
        string editorUserId, string ownerUserId, SaveCarryPlan input, CancellationToken ct = default)
    {
        if (!await HasAccessAsync(editorUserId, ownerUserId, LedgerAccess.Edit, ct))
            return false;
        var change = await SaveCoreAsync(ownerUserId, input, ct);
        if ((change.OldMinor ?? 0) != change.NewMinor && notifications is not null)
            await notifications.NotifyPlanChangeAsync(new PlanChange(
                ownerUserId, editorUserId, BudgetNotificationKind.CapChanged, input.CategoryId, change.CategoryName,
                input.Year, input.Month, change.OldMinor, change.NewMinor), ct);
        return true;
    }

    private async Task<bool> HasAccessAsync(string callerUserId, string ownerUserId, LedgerAccess needed, CancellationToken ct)
    {
        if (callerUserId == ownerUserId)
            return true;
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await LedgerAccessCheck.GetAsync(db, callerUserId, ownerUserId, ct) >= needed;
    }

    /// <summary>
    /// History for the picker. <paramref name="userId"/> is the already-resolved Budget owner. Null when
    /// the category isn't theirs.
    /// </summary>
    public async Task<CarryHistory?> GetHistoryAsync(
        string userId, int categoryId, int year, int month, YearMonth? before,
        CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var category = await db.Categories
            .Where(c => c.Id == categoryId && c.UserId == userId)
            .Select(c => new { c.DefaultBudgetMinor, c.DefaultBudgetCarryOver })
            .FirstOrDefaultAsync(ct);
        if (category is null)
            return null;

        var rows = (await db.Budgets
                .Where(b => b.UserId == userId && b.CategoryId == categoryId)
                .Select(b => new { b.Year, b.Month, b.LimitMinor, b.EnableCarryOver })
                .ToListAsync(ct))
            .ToDictionary(b => Idx(b.Year, b.Month), b => new BudgetRow(b.LimitMinor, b.EnableCarryOver));
        var spent = (await db.Transactions
                .Where(t => t.UserId == userId && t.CategoryId == categoryId
                            && t.Type == TransactionType.Standard)
                .Select(t => new { t.Date, t.AmountMinor })
                .ToListAsync(ct))
            .GroupBy(t => Idx(t.Date.Year, t.Date.Month))
            .ToDictionary(g => g.Key, g => g.Sum(t => t.AmountMinor));
        var plan = await db.CarryOverPlans.AsNoTracking().Include(p => p.Months)
            .FirstOrDefaultAsync(p => p.UserId == userId && p.CategoryId == categoryId, ct);

        CarryHistoryMonth Fact(int idx)
        {
            rows.TryGetValue(idx, out var row);
            var s = spent.GetValueOrDefault(idx);
            var budget = CarryOverMath.Allowance(row?.LimitMinor, category.DefaultBudgetMinor);
            return new CarryHistoryMonth(
                idx / 12, idx % 12 + 1, budget, s, (budget ?? 0) - s, budget is not null,
                CarryOverMath.CarryOn(row?.Carry, category.DefaultBudgetMinor, category.DefaultBudgetCarryOver));
        }

        var viewed = Idx(year, month);
        var prefill = BuildPrefill(plan, Fact(viewed).CarryOn, viewed, rows, Fact);

        var upper = before is not null ? Idx(before.Year, before.Month)
            : prefill.KeepStart ? Idx(prefill.Start.Year, prefill.Start.Month)
            : viewed;
        var months = new List<CarryHistoryMonth>();
        var hasOlder = false;
        var activity = rows.Keys.Concat(spent.Keys).ToList();
        if (activity.Count > 0)
        {
            var earliest = activity.Min();
            var floor = Math.Max(earliest, upper - PageMonths);
            for (var idx = upper - 1; idx >= floor; idx--)
                months.Add(Fact(idx));
            hasOlder = earliest < floor;
        }
        return new CarryHistory(months, hasOlder, prefill);
    }

    private static CarryPrefill BuildPrefill(
        CarryOverPlan? plan, bool carryOnNow, int viewed, IReadOnlyDictionary<int, BudgetRow> rows,
        Func<int, CarryHistoryMonth> fact)
    {
        IReadOnlyList<CarryHistoryMonth> Facts(IEnumerable<CarryPick> picks) =>
            picks.Select(p => fact(Idx(p.Year, p.Month))).ToList();

        if (plan is not null)
        {
            var start = Idx(plan.StartYear, plan.StartMonth);
            var planPicks = plan.Months.OrderBy(m => Idx(m.Year, m.Month))
                .Select(m => new CarryPick(m.Year, m.Month, m.Treatment)).ToList();
            var from = plan.RangeFromYear is { } fy && plan.RangeFromMonth is { } fm ? new YearMonth(fy, fm) : null;
            var to = plan.RangeToYear is { } ty && plan.RangeToMonth is { } tm ? new YearMonth(ty, tm) : null;

            if (carryOnNow)
            {
                var auto = new List<CarryHistoryMonth>();
                for (var idx = viewed - 1; idx >= start; idx--)
                    auto.Add(fact(idx));
                return new CarryPrefill(plan.Mode, new YearMonth(plan.StartYear, plan.StartMonth), true,
                    from, to, planPicks, Facts(planPicks), auto);
            }

            // Re-enabling: Start moves to the viewed month; the months in between become ordinary picks.
            var picks = planPicks.Where(p => Idx(p.Year, p.Month) < viewed).ToList();
            var added = false;
            for (var idx = start; idx < viewed; idx++)
                if (fact(idx).CarryOn)
                {
                    var ym = Ym(idx);
                    picks.Add(new CarryPick(ym.Year, ym.Month, CarryMonthTreatment.Count));
                    added = true;
                }
            var mode = plan.Mode;
            if (added || (mode == CarryOverMode.Range && picks.Count != planPicks.Count))
                mode = CarryOverMode.Pick;
            var keepRange = mode == CarryOverMode.Range;
            return new CarryPrefill(mode, Ym(viewed), false, keepRange ? from : null, keepRange ? to : null,
                picks, Facts(picks), []);
        }

        if (carryOnNow && rows.Count > 0)
        {
            // Legacy Carry-over: bring in every month since the first budget row, as the old maths did.
            var picks = new List<CarryPick>();
            for (var idx = rows.Keys.Min(); idx < viewed; idx++)
            {
                var ym = Ym(idx);
                picks.Add(new CarryPick(ym.Year, ym.Month, CarryMonthTreatment.Count));
            }
            return new CarryPrefill(CarryOverMode.Pick, Ym(viewed), false, null, null, picks, Facts(picks), []);
        }

        return new CarryPrefill(CarryOverMode.Fresh, Ym(viewed), false, null, null, [], [], []);
    }

    /// <summary>
    /// Saves the plan and turns Carry-over on for the viewed month in one transaction. Throws
    /// <see cref="CarryPlanException"/> on invalid input, including a category that isn't the owner's.
    /// </summary>
    public async Task SaveAsync(
        string userId, SaveCarryPlan input, CancellationToken ct = default)
        => await SaveCoreAsync(userId, input, ct);

    private async Task<(long? OldMinor, long NewMinor, string CategoryName)> SaveCoreAsync(
        string userId, SaveCarryPlan input, CancellationToken ct)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var categoryName = await db.Categories.Where(c => c.Id == input.CategoryId && c.UserId == userId)
            .Select(c => c.Name).FirstOrDefaultAsync(ct);
        if (categoryName is null)
            throw new CarryPlanException("That category doesn't exist.");

        static bool Valid(int y, int m) => m is >= 1 and <= 12 && y > 0;
        if (!Valid(input.Year, input.Month)
            || input.Months.Any(p => !Valid(p.Year, p.Month))
            || (input.RangeFrom is { } rf && !Valid(rf.Year, rf.Month))
            || (input.RangeTo is { } rt && !Valid(rt.Year, rt.Month)))
            throw new CarryPlanException("Month must be 1–12.");

        var limitMinor = Money.ToMinor(input.Limit);
        if (limitMinor <= 0)
            throw new CarryPlanException("Set a budget before turning on Carry-over.");

        if (input.Mode == CarryOverMode.Fresh && input.Months.Count > 0)
            throw new CarryPlanException("Start fresh can't include months.");

        var pickIdx = input.Months.Select(p => Idx(p.Year, p.Month)).ToList();
        if (pickIdx.Distinct().Count() != pickIdx.Count)
            throw new CarryPlanException("Each month can only be picked once.");

        await using var tx = await db.Database.BeginTransactionAsync(ct);

        var plan = await db.CarryOverPlans.Include(p => p.Months)
            .FirstOrDefaultAsync(p => p.UserId == userId && p.CategoryId == input.CategoryId, ct);
        var start = input.KeepStart && plan is not null
            ? new YearMonth(plan.StartYear, plan.StartMonth)
            : new YearMonth(input.Year, input.Month);
        var startIdx = Idx(start.Year, start.Month);

        if (pickIdx.Any(i => i >= startIdx))
            throw new CarryPlanException("Pick months before the start month.");

        if (input.Mode == CarryOverMode.Range)
        {
            if (input.RangeFrom is null || input.RangeTo is null)
                throw new CarryPlanException("The range doesn't match the months picked.");
            var from = Idx(input.RangeFrom.Year, input.RangeFrom.Month);
            var to = Idx(input.RangeTo.Year, input.RangeTo.Month);
            if (from > to || !pickIdx.OrderBy(i => i).SequenceEqual(Enumerable.Range(from, to - from + 1)))
                throw new CarryPlanException("The range doesn't match the months picked.");
        }

        if (plan is null)
        {
            plan = new CarryOverPlan { UserId = userId, CategoryId = input.CategoryId };
            db.CarryOverPlans.Add(plan);
        }
        else if (plan.Months.Count > 0)
        {
            // Unique (PlanId, Year, Month): clear the old months before inserting the new ones.
            db.CarryOverPlanMonths.RemoveRange(plan.Months);
            await db.SaveChangesAsync(ct);
            plan.Months.Clear();
        }

        var isRange = input.Mode == CarryOverMode.Range;
        plan.Mode = input.Mode;
        plan.StartYear = start.Year;
        plan.StartMonth = start.Month;
        plan.RangeFromYear = isRange ? input.RangeFrom!.Year : null;
        plan.RangeFromMonth = isRange ? input.RangeFrom!.Month : null;
        plan.RangeToYear = isRange ? input.RangeTo!.Year : null;
        plan.RangeToMonth = isRange ? input.RangeTo!.Month : null;
        foreach (var p in input.Months)
            plan.Months.Add(new CarryOverPlanMonth { Year = p.Year, Month = p.Month, Treatment = p.Treatment });

        var budget = await db.Budgets.FirstOrDefaultAsync(
            b => b.UserId == userId && b.CategoryId == input.CategoryId
                 && b.Year == input.Year && b.Month == input.Month, ct);
        long? oldMinor = budget?.LimitMinor;
        if (budget is null)
            db.Budgets.Add(new Budget
            {
                UserId = userId, CategoryId = input.CategoryId, Year = input.Year, Month = input.Month,
                LimitMinor = limitMinor, EnableCarryOver = true,
            });
        else
        {
            budget.LimitMinor = limitMinor;
            budget.EnableCarryOver = true;
        }

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (oldMinor, limitMinor, categoryName);
    }
}
