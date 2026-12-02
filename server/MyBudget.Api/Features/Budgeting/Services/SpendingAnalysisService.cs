using System.Globalization;
using Microsoft.EntityFrameworkCore;
using MyBudget.Data;
using MyBudget.Features.Budgeting.Domain;
using MyBudget.Features.Budgeting.Dtos;

namespace MyBudget.Features.Budgeting.Services;

/// <summary>
/// The Reports view's analysis: category trend vs baseline, merchants, weekday pattern, the as-of
/// month's pace + projection against budget, and ranked insights (<see cref="SpendingInsightRules"/>).
/// Read-only and scoped to <c>userId</c>; one short-lived context per call. "Spending" is Standard
/// expense rows (transfers excluded), and
/// only rows dated on/before <c>asOf</c> count, so the current month is month-to-date.
/// </summary>
public sealed class SpendingAnalysisService(IDbContextFactory<AppDbContext> dbFactory)
{
    public const int EarlyMonthDays = 7;           // before this, the month is too young to extrapolate
    public const int LinearMinRows = 2;            // repeat spend (this many rows this month) extrapolates linearly…
    public const int LinearMinSpanDays = 5;        // …only when those rows are spread over at least this many days
    public const int FullFirstMonthMaxDay = 7;     // a first month tracked from after this day is partial (not averaged)
    public const int MinAvgHistoryMonths = 2;      // full months of history before "Avg / month" is shown
    public const int MinUsualHistoryMonths = 3;    // prior months with spending before "usual" comparisons are made
    public const int TopMerchants = 8;
    public const long LargeChargeFloorMinor = 10_000;  // $100
    public const int LargeChargeMultiple = 3;
    public const int LargeChargeMinSamples = 4;
    public const int LargeChargeLookbackDays = 30;

    public async Task<SpendingAnalysis> AnalyseAsync(
        string userId, int months, DateOnly asOf, IReadOnlyList<ReportSubscription> subscriptions,
        CancellationToken ct = default)
    {
        months = Math.Max(1, months);
        var curMonth = new DateOnly(asOf.Year, asOf.Month, 1);
        var windowStart = curMonth.AddMonths(-(months - 1));
        var lastMonth = curMonth.AddMonths(-1);
        // Every window month plus the baselines (3 months before the last complete month).
        var loadStart = Min(windowStart.AddMonths(-3), curMonth.AddMonths(-4));

        await using var db = await dbFactory.CreateDbContextAsync(ct);

        var rows = await db.Transactions
            .Where(t => t.UserId == userId && t.Type == TransactionType.Standard
                        && t.Date >= loadStart && t.Date <= asOf)
            .Select(t => new Row(t.Date, t.AmountMinor, t.CategoryId, t.Category.Kind,
                t.Category.Name, t.Category.ColorHex, t.Category.Group, t.Merchant, t.Description))
            .ToListAsync(ct);

        var spend = rows.Where(r => r.Kind == CategoryKind.Expense).ToList();
        var income = rows.Where(r => r.Kind == CategoryKind.Income).ToList();
        var windowSpend = spend.Where(r => r.Date >= windowStart).ToList();

        static bool In(Row r, DateOnly m) => r.Date.Year == m.Year && r.Date.Month == m.Month;
        long SpendIn(DateOnly m) => spend.Where(r => In(r, m)).Sum(r => r.AmountMinor);
        long IncomeIn(DateOnly m) => income.Where(r => In(r, m)).Sum(r => r.AmountMinor);

        var windowMonths = Enumerable.Range(0, months).Select(i => windowStart.AddMonths(i)).ToList();
        var completeMonths = windowMonths.Where(m => m < curMonth).ToList();
        // History begins with the first month holding any transaction; earlier window months are empty
        // because the user wasn't tracking yet, so they mustn't drag the average down. A first month
        // whose first row lands after FullFirstMonthMaxDay was only partly tracked, so it's skipped too.
        var historyStart = curMonth;
        if (rows.Count > 0)
        {
            var first = rows.Min(r => r.Date);
            historyStart = new DateOnly(first.Year, first.Month, 1);
            if (first.Day > FullFirstMonthMaxDay) historyStart = historyStart.AddMonths(1);
        }
        var avgMonths = completeMonths.Where(m => m >= historyStart).ToList();

        // ── trend + summary ──
        var trend = windowMonths
            .Select(m => new ReportTrendPoint(m.Year, m.Month, m.ToString("MMM", CultureInfo.InvariantCulture), IncomeIn(m), SpendIn(m)))
            .ToList();
        var totalIncome = trend.Sum(t => t.IncomeMinor);
        var totalSpent = trend.Sum(t => t.ExpenseMinor);
        var net = totalIncome - totalSpent;
        var summary = new SpendSummary(
            totalIncome, totalSpent, net,
            totalIncome > 0 ? (int)Math.Round(net * 100d / totalIncome) : 0,
            avgMonths.Count >= MinAvgHistoryMonths ? avgMonths.Sum(SpendIn) / avgMonths.Count : null,
            avgMonths.Count);

        // ── categories ──
        var baselineMonths = Enumerable.Range(2, 3).Select(i => curMonth.AddMonths(-i)).ToList();
        // A "usual" needs every baseline month to have spending, else it's an average over empty months.
        var baselineReady = baselineMonths.Count(m => SpendIn(m) > 0) >= MinUsualHistoryMonths;
        var categories = windowSpend
            .GroupBy(r => r.CategoryId)
            .Select(g =>
            {
                var first = g.First();
                var total = g.Sum(r => r.AmountMinor);
                var all = spend.Where(r => r.CategoryId == g.Key).ToList();
                var last = all.Where(r => In(r, lastMonth)).Sum(r => r.AmountMinor);
                var baseline = baselineReady
                    ? baselineMonths.Sum(m => all.Where(r => In(r, m)).Sum(r => r.AmountMinor)) / baselineMonths.Count
                    : 0;
                return new CategorySpend(
                    g.Key, first.CategoryName, first.ColorHex, first.Group.ToString(), total,
                    totalSpent > 0 ? (int)Math.Round(total * 100d / totalSpent) : 0,
                    windowMonths.Select(m => g.Where(r => In(r, m)).Sum(r => r.AmountMinor)).ToList(),
                    last, baseline,
                    baseline > 0 ? (int)Math.Round((last - baseline) * 100d / baseline) : null);
            })
            .OrderByDescending(c => c.TotalMinor)
            .ToList();

        // ── merchants (Merchant, else Description; case/whitespace-insensitive) ──
        var merchants = windowSpend
            .Select(r => (r, name: (r.Merchant ?? r.Description)?.Trim()))
            .Where(x => !string.IsNullOrEmpty(x.name))
            .GroupBy(x => x.name!.ToLowerInvariant())
            .Select(g =>
            {
                var total = g.Sum(x => x.r.AmountMinor);
                var display = g.GroupBy(x => x.name!).OrderByDescending(n => n.Count()).First().Key;
                var topCat = g.GroupBy(x => x.r.CategoryName).OrderByDescending(c => c.Sum(x => x.r.AmountMinor)).First().Key;
                return new MerchantSpend(display, total, g.Count(), total / g.Count(), topCat);
            })
            .OrderByDescending(m => m.TotalMinor)
            .Take(TopMerchants)
            .ToList();

        // ── weekday averages (Mon..Sun) over every such day in the window ──
        var dayCount = new int[7];
        for (var d = windowStart; d <= asOf; d = d.AddDays(1)) dayCount[Dow(d)]++;
        var daySum = new long[7];
        foreach (var r in windowSpend) daySum[Dow(r.Date)] += r.AmountMinor;
        var weekday = Enumerable.Range(0, 7).Select(i => dayCount[i] > 0 ? daySum[i] / dayCount[i] : 0).ToList();

        // ── pace for the as-of month ──
        // History-aware projection, per category: spent so far + what that category usually spends
        // AFTER this day of the month (avg over the prior 3 months the user has data for). So a rent
        // payment on the 1st adds nothing more, while steady groceries add their usual remainder. A
        // category with no history - or any category while the account's history is thin (fewer than 3
        // prior months with spending) - runs forward at its daily rate once it's repeat spend (>= 2 rows)
        // and the month is past day 7 — otherwise a one-off would be multiplied up.
        var day = asOf.Day;
        var daysInMonth = DateTime.DaysInMonth(asOf.Year, asOf.Month);
        var histMonths = Enumerable.Range(1, 3).Select(i => curMonth.AddMonths(-i)).ToList();
        var histRows = spend.Where(r => r.Date >= histMonths[^1] && r.Date < curMonth).ToList();
        var histDivisor = Math.Max(1, histMonths.Count(m => histRows.Any(r => In(r, m))));
        var curRows = spend.Where(r => In(r, curMonth)).ToList();
        var spentNow = curRows.Sum(r => r.AmountMinor);
        var histReady = histMonths.Count(m => SpendIn(m) > 0) >= MinUsualHistoryMonths;
        long? usual = histReady ? histMonths.Sum(SpendIn) / histMonths.Count : null;

        long ProjectCategory(int categoryId)
        {
            var cur = curRows.Where(r => r.CategoryId == categoryId).ToList();
            var s = cur.Sum(r => r.AmountMinor);
            var hist = histRows.Where(r => r.CategoryId == categoryId).ToList();
            long Historic() => s + hist.Where(r => r.Date.Day > day).Sum(r => r.AmountMinor) / histDivisor;
            if (hist.Count > 0 && histReady) return Historic();
            // Repeat spend only: enough rows AND spread out, so a bill split over two days (rent $750 on
            // the 1st + $750 on the 2nd) is never multiplied up.
            if (day >= EarlyMonthDays && cur.Count >= LinearMinRows
                && cur.Max(r => r.Date.Day) - cur.Min(r => r.Date.Day) >= LinearMinSpanDays)
                return s * daysInMonth / day;
            return hist.Count > 0 ? Historic() : s;
        }

        var projectedTotal = curRows.Select(r => r.CategoryId).Concat(histRows.Select(r => r.CategoryId))
            .Distinct().Sum(ProjectCategory);

        var budgetNow = await BudgetingService.BuildMonthlyReportAsync(db, userId, asOf.Year, asOf.Month, ct);
        var paceCats = budgetNow
            .Where(b => b.Kind == CategoryKind.Expense && b.LimitMinor is > 0)
            .Select(b =>
            {
                var s = curRows.Where(r => r.CategoryId == b.CategoryId).Sum(r => r.AmountMinor);
                var budget = b.LimitMinor!.Value;
                var projected = ProjectCategory(b.CategoryId);
                // AtLimit = the cap is used up AND more spend is still projected; a fixed bill paid in
                // full (nothing more projected) stays OnTrack.
                var status = s > budget ? "Over"
                    : s == budget && day < daysInMonth && projected > budget ? "AtLimit"
                    : projected > budget ? "AtRisk"
                    : "OnTrack";
                return new CategoryPace(b.CategoryId, b.CategoryName, b.ColorHex, s, budget, projected, status);
            })
            .OrderByDescending(p => (double)p.ProjectedMinor / p.BudgetMinor)
            .ToList();
        var pace = new MonthPace(day, daysInMonth, spentNow, projectedTotal,
            paceCats.Sum(p => p.BudgetMinor), usual, paceCats);

        // ── insight inputs ──
        var overCounts = new Dictionary<int, (string name, int over, long spent)>();
        for (var i = 1; i <= 3; i++)
        {
            var m = curMonth.AddMonths(-i);
            foreach (var b in await BudgetingService.BuildMonthlyReportAsync(db, userId, m.Year, m.Month, ct))
            {
                if (b.Kind != CategoryKind.Expense) continue;
                var cur = overCounts.GetValueOrDefault(b.CategoryId, (b.CategoryName, 0, 0));
                overCounts[b.CategoryId] = (cur.name, cur.over + (b.LimitMinor is { } cap && b.SpentMinor > cap ? 1 : 0), cur.spent + b.SpentMinor);
            }
        }
        var chronic = overCounts
            .Select(kv => new ChronicCandidate(kv.Key, kv.Value.name, kv.Value.over, kv.Value.spent / 3))
            .ToList();

        var since = asOf.AddDays(-LargeChargeLookbackDays);
        var large = windowSpend
            .GroupBy(r => r.CategoryId)
            .Where(g => g.Count() >= LargeChargeMinSamples)
            .SelectMany(g =>
            {
                var median = Median(g.Select(r => r.AmountMinor));
                var floor = Math.Max(LargeChargeFloorMinor, median * LargeChargeMultiple);
                return g.Where(r => r.Date > since && r.AmountMinor >= floor)
                    .Select(r => new LargeChargeCandidate(
                        (r.Merchant ?? r.Description)?.Trim() is { Length: > 0 } n ? n : r.CategoryName,
                        r.AmountMinor, r.Date, r.CategoryId, r.CategoryName, median));
            })
            .ToList();

        var insights = SpendingInsightRules.Build(new SpendingInsightInput(
            categories, pace, chronic, large,
            completeMonths.Count > 0 ? completeMonths.Sum(IncomeIn) / completeMonths.Count : totalIncome,
            subscriptions.Sum(s => s.MonthlyCostMinor),
            IncomeIn(lastMonth), SpendIn(lastMonth)));

        return new SpendingAnalysis(
            months, asOf, summary, trend, pace, categories, merchants, weekday, insights,
            subscriptions, subscriptions.Sum(s => s.MonthlyCostMinor), [], 0, baselineReady);
    }

    private sealed record Row(
        DateOnly Date, long AmountMinor, int CategoryId, CategoryKind Kind,
        string CategoryName, string? ColorHex, BudgetGroup Group, string? Merchant, string? Description);

    private static int Dow(DateOnly d) => ((int)d.DayOfWeek + 6) % 7; // Monday = 0

    private static DateOnly Min(DateOnly a, DateOnly b) => a < b ? a : b;

    private static long Median(IEnumerable<long> values)
    {
        var s = values.Order().ToList();
        return s.Count % 2 == 1 ? s[s.Count / 2] : (s[s.Count / 2 - 1] + s[s.Count / 2]) / 2;
    }
}
