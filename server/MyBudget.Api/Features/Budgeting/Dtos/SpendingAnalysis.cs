namespace MyBudget.Features.Budgeting.Dtos;

/// <summary>
/// The Reports view in one read: where the money went over a trailing window, whether the current
/// month is on track, and a ranked list of rule-based insights. All money is minor units (cents).
/// "Spending" is Standard expense rows (transfers excluded). Built by <see cref="Services.SpendingAnalysisService"/>. <see cref="BaselineReady"/>
/// is true once the category "usual" baselines are meaningful (3 baseline months with spending).
/// </summary>
public sealed record SpendingAnalysis(
    int Months,
    DateOnly AsOf,
    SpendSummary Summary,
    IReadOnlyList<ReportTrendPoint> Trend,
    MonthPace Pace,
    IReadOnlyList<CategorySpend> Categories,
    IReadOnlyList<MerchantSpend> Merchants,
    IReadOnlyList<long> WeekdayAvgMinor,
    IReadOnlyList<SpendingInsight> Insights,
    IReadOnlyList<ReportSubscription> Subscriptions,
    long MonthlyDripMinor,
    IReadOnlyList<ReportHabit> Habits,
    long MonthlyHabitsMinor,
    bool BaselineReady = false);

/// <summary>One month of the cashflow trend chart. Net is derived client-side (income − expense).</summary>
public sealed record ReportTrendPoint(int Year, int Month, string Label, long IncomeMinor, long ExpenseMinor);

/// <summary>One recurring expense normalised to monthly cost — the "structural drip".</summary>
public sealed record ReportSubscription(string Name, long MonthlyCostMinor, string FrequencyLabel);

/// <summary>One discretionary repeat-purchase habit.</summary>
public sealed record ReportHabit(string Description, int Occurrences, long MonthlyCostMinor, long AnnualCostMinor);

/// <summary>
/// Window totals. <see cref="AvgMonthlySpendMinor"/> averages the <em>complete</em> window months since the
/// user's history began (months before the first logged transaction don't dilute it; the current month is
/// partial). <see cref="AvgMonths"/> is how many months that is; the average is null when it's below
/// <see cref="Services.SpendingAnalysisService.MinAvgHistoryMonths"/> (not enough history to be honest).
/// </summary>
public sealed record SpendSummary(long IncomeMinor, long SpentMinor, long NetMinor, int SavingsRatePct,
    long? AvgMonthlySpendMinor, int AvgMonths);

/// <summary>
/// Month-to-date pace for the as-of month. <see cref="ProjectedMinor"/> is history-aware per category:
/// spent so far + what the category usually spends after this day (lump sums like rent add nothing).
/// While history is thin (fewer than <see cref="Services.SpendingAnalysisService.MinUsualHistoryMonths"/>
/// prior months with spending), or for a category with none, repeat spending (2+ rows this month, past
/// day 7) runs forward at its daily rate instead. <see cref="UsualMinor"/> is the average spend of the
/// three complete months before it, or null until all three have spending.
/// </summary>
public sealed record MonthPace(
    int DayOfMonth, int DaysInMonth, long SpentMinor, long ProjectedMinor,
    long BudgetedMinor, long? UsualMinor, IReadOnlyList<CategoryPace> Categories);

/// <summary>
/// One budgeted category's month-to-date pace. Status: "Over" (spent &gt; budget) | "AtLimit" (spent has
/// reached the budget with days left and more spend is projected) | "AtRisk" (projected &gt; budget) |
/// "OnTrack" (incl. a fixed bill paid in full with nothing more projected).
/// </summary>
public sealed record CategoryPace(
    int CategoryId, string Name, string? ColorHex, long SpentMinor, long BudgetMinor, long ProjectedMinor, string Status);

/// <summary>
/// One expense category across the window. <see cref="MonthlyMinor"/> aligns with the trend points.
/// <see cref="LastMonthMinor"/> is the most recent complete month; <see cref="BaselineMinor"/> the average
/// of the three months before that (0 until all three have spending); <see cref="ChangePct"/> is null when
/// there's no baseline.
/// </summary>
public sealed record CategorySpend(
    int CategoryId, string Name, string? ColorHex, string Group,
    long TotalMinor, int SharePct, IReadOnlyList<long> MonthlyMinor,
    long LastMonthMinor, long BaselineMinor, int? ChangePct);

/// <summary>A payee across the window (Merchant, else Description; grouped case-insensitively).</summary>
public sealed record MerchantSpend(string Name, long TotalMinor, int Count, long AvgMinor, string TopCategory);

/// <summary>One ranked, rule-based insight. Severity: "Alert" | "Warning" | "Info" | "Good".</summary>
public sealed record SpendingInsight(string Kind, string Severity, string Title, string Detail, long AmountMinor, int? CategoryId);
