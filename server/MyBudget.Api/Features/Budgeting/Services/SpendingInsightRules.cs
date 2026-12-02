using System.Globalization;
using MyBudget.Features.Budgeting.Dtos;

namespace MyBudget.Features.Budgeting.Services;

/// <summary>A category over its budget in some of the last three complete months.</summary>
public sealed record ChronicCandidate(int CategoryId, string Name, int OverMonths, long AvgSpendMinor);

/// <summary>A recent transaction well above its category's typical (median) purchase.</summary>
public sealed record LargeChargeCandidate(
    string Name, long AmountMinor, DateOnly Date, int CategoryId, string CategoryName, long TypicalMinor);

/// <summary>Everything the rules read; assembled by <see cref="SpendingAnalysisService"/>.</summary>
public sealed record SpendingInsightInput(
    IReadOnlyList<CategorySpend> Categories,
    MonthPace Pace,
    IReadOnlyList<ChronicCandidate> Chronic,
    IReadOnlyList<LargeChargeCandidate> LargeCharges,
    long AvgMonthlyIncomeMinor,
    long MonthlyDripMinor,
    long LastMonthIncomeMinor,
    long LastMonthSpentMinor);

/// <summary>
/// Turns the Reports aggregates into a short, ranked list of plain-language insights. Pure (no DB, no
/// clock) so every threshold is unit-tested. Ranked Alert → Warning → Info → Good, then by amount; capped
/// at <see cref="MaxInsights"/>.
/// </summary>
public static class SpendingInsightRules
{
    public const int MaxInsights = 6;
    public const double SpikeRatio = 1.30;
    public const double DropRatio = 0.75;
    public const long MinMoveMinor = 5_000;          // $50 — ignore small swings
    public const int ChronicMinMonths = 2;           // of the last 3 complete months
    public const double SubscriptionShare = 0.10;    // of average monthly income
    public const int MaxLargeCharges = 2;

    private static readonly string[] SeverityOrder = ["Alert", "Warning", "Info", "Good"];

    public static IReadOnlyList<SpendingInsight> Build(SpendingInsightInput input)
    {
        var list = new List<SpendingInsight>();
        var daysLeft = input.Pace.DaysInMonth - input.Pace.DayOfMonth;

        foreach (var p in input.Pace.Categories)
        {
            if (p.Status == "Over")
            {
                var over = p.SpentMinor - p.BudgetMinor;
                list.Add(new("OverBudget", "Alert", $"{p.Name} is over budget",
                    $"{Fmt(p.SpentMinor)} spent of a {Fmt(p.BudgetMinor)} budget — {Fmt(over)} over" +
                    (daysLeft > 0 ? $", with {daysLeft} {(daysLeft == 1 ? "day" : "days")} left." : "."),
                    over, p.CategoryId));
            }
            // AtLimit already implies more spend is projected (a paid-in-full bill stays OnTrack).
            else if (p.Status == "AtLimit")
            {
                list.Add(new("BudgetAtLimit", "Warning", $"{p.Name} has used its whole budget",
                    $"All {Fmt(p.BudgetMinor)} is spent with {daysLeft} {(daysLeft == 1 ? "day" : "days")} left — anything more goes over.",
                    p.ProjectedMinor - p.BudgetMinor, p.CategoryId));
            }
            else if (p.Status == "AtRisk")
            {
                list.Add(new("BudgetAtRisk", "Warning", $"{p.Name} is on pace to go over",
                    $"At this rate you'll spend about {Fmt(p.ProjectedMinor)} against a {Fmt(p.BudgetMinor)} budget.",
                    p.ProjectedMinor - p.BudgetMinor, p.CategoryId));
            }
        }

        foreach (var c in input.Chronic.Where(c => c.OverMonths >= ChronicMinMonths))
        {
            list.Add(new("ChronicOverspend", "Warning", $"{c.Name} keeps going over",
                $"Over budget in {c.OverMonths} of the last 3 months. You usually spend about {Fmt(c.AvgSpendMinor)} — a more realistic budget?",
                c.AvgSpendMinor, c.CategoryId));
        }

        foreach (var c in input.Categories.Where(c => c.BaselineMinor > 0))
        {
            var diff = c.LastMonthMinor - c.BaselineMinor;
            if (c.LastMonthMinor >= c.BaselineMinor * SpikeRatio && diff >= MinMoveMinor)
                list.Add(new("CategorySpike", "Warning", $"{c.Name} jumped {c.ChangePct}% last month",
                    $"You spent {Fmt(c.LastMonthMinor)} against a usual {Fmt(c.BaselineMinor)}.", diff, c.CategoryId));
            else if (c.LastMonthMinor <= c.BaselineMinor * DropRatio && -diff >= MinMoveMinor)
                list.Add(new("CategoryDrop", "Good", $"{c.Name} is down {-c.ChangePct}%",
                    $"{Fmt(c.LastMonthMinor)} last month vs a usual {Fmt(c.BaselineMinor)} — {Fmt(-diff)} kept.", -diff, c.CategoryId));
        }

        foreach (var l in input.LargeCharges.OrderByDescending(l => l.AmountMinor).Take(MaxLargeCharges))
        {
            var times = l.TypicalMinor > 0 ? Math.Round((double)l.AmountMinor / l.TypicalMinor, 1) : 0;
            list.Add(new("LargeCharge", "Info", $"Unusual charge: {l.Name}",
                $"{Fmt(l.AmountMinor)} on {l.Date.ToString("MMM d", CultureInfo.InvariantCulture)}" +
                (times > 0 ? $" — about {times.ToString(CultureInfo.InvariantCulture)}× a typical {l.CategoryName} purchase." : "."),
                l.AmountMinor, l.CategoryId));
        }

        if (input.AvgMonthlyIncomeMinor > 0 && input.MonthlyDripMinor >= input.AvgMonthlyIncomeMinor * SubscriptionShare)
        {
            var pct = (int)Math.Round(input.MonthlyDripMinor * 100d / input.AvgMonthlyIncomeMinor);
            list.Add(new("SubscriptionLoad", "Info", $"Recurring bills take {pct}% of your income",
                $"{Fmt(input.MonthlyDripMinor)} a month is committed before you spend a dollar. Worth a review?",
                input.MonthlyDripMinor, null));
        }

        if (input.LastMonthIncomeMinor > 0 && input.LastMonthSpentMinor > input.LastMonthIncomeMinor)
        {
            var gap = input.LastMonthSpentMinor - input.LastMonthIncomeMinor;
            list.Add(new("NegativeCashflow", "Alert", "You spent more than you earned last month",
                $"{Fmt(input.LastMonthSpentMinor)} out vs {Fmt(input.LastMonthIncomeMinor)} in — {Fmt(gap)} short.",
                gap, null));
        }

        return list
            .OrderBy(i => Array.IndexOf(SeverityOrder, i.Severity))
            .ThenByDescending(i => i.AmountMinor)
            .Take(MaxInsights)
            .ToList();
    }

    // Whole dollars, invariant: "$1,234".
    private static string Fmt(long minor) =>
        "$" + Math.Round(minor / 100m, MidpointRounding.AwayFromZero).ToString("#,0", CultureInfo.InvariantCulture);
}
