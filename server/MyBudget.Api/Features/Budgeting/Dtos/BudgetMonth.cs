using MyBudget.Features.Budgeting.Domain;

namespace MyBudget.Features.Budgeting.Dtos;

/// <summary>
/// Health of one category's monthly Cap. <see cref="None"/> = no Cap and no spend (idle);
/// <see cref="Unbudgeted"/> = spending with no Cap set; otherwise spend measured against the
/// effective Cap (<see cref="Warn"/> from <see cref="BudgetMonthRow.WarnRatio"/> used).
/// </summary>
public enum BudgetStatus { None = 0, Good = 1, Warn = 2, Over = 3, Unbudgeted = 4 }

/// <summary>
/// One expense category within a month. <see cref="TemplateMinor"/> is the planned amount (an explicit
/// month Cap, or the Default cap when <see cref="IsFromDefault"/>); <see cref="BudgetMinor"/> is the
/// <em>effective</em> Cap in force: template + <see cref="CarryOverMinor"/>, floored at 0.
/// </summary>
public sealed record BudgetMonthRow(
    int CategoryId,
    string Name,
    BudgetGroup Group,
    string? ColorHex,
    long TemplateMinor,
    bool CarryOverEnabled,
    long CarryOverMinor,
    bool IsFromDefault,
    long SpentMinor)
{
    /// <summary>Share of the Cap used at which a category reads as "nearly spent".</summary>
    public const double WarnRatio = 0.8;

    public bool HasBudget => TemplateMinor > 0;
    public long BudgetMinor => HasBudget ? Math.Max(0, TemplateMinor + CarryOverMinor) : 0;
    public long LeftMinor => BudgetMinor - SpentMinor;

    public BudgetStatus Status =>
        !HasBudget ? (SpentMinor > 0 ? BudgetStatus.Unbudgeted : BudgetStatus.None)
        : SpentMinor > BudgetMinor ? BudgetStatus.Over
        : BudgetMinor > 0 && (double)SpentMinor / BudgetMinor >= WarnRatio ? BudgetStatus.Warn
        : BudgetStatus.Good;
}

/// <summary>One display group (Essentials/Lifestyle/Goals) and its categories, with group rollups.</summary>
public sealed record BudgetMonthGroup(BudgetGroup Group, IReadOnlyList<BudgetMonthRow> Categories)
{
    public long BudgetMinor => Categories.Sum(c => c.BudgetMinor);
    public long SpentMinor => Categories.Sum(c => c.SpentMinor);
}

/// <summary>
/// A month of conventional budgeting: income received (<see cref="UpcomingIncomeMinor"/> stays 0 until
/// recurring transactions exist), the total effective Cap across categories, and everything spent.
/// <see cref="LeftToSpendMinor"/> = budgeted − <em>all</em> spending, so spending in a category with no Cap
/// (<see cref="UnbudgetedSpentMinor"/>) still eats into it. <see cref="NetMinor"/> = income − spending.
/// </summary>
public sealed record BudgetMonth(
    int Year,
    int Month,
    long IncomeMinor,
    long UpcomingIncomeMinor,
    IReadOnlyList<BudgetMonthGroup> Groups)
{
    public long BudgetedMinor => Groups.Sum(g => g.BudgetMinor);
    public long SpentMinor => Groups.Sum(g => g.SpentMinor);
    public long UnbudgetedSpentMinor =>
        Groups.SelectMany(g => g.Categories).Where(c => !c.HasBudget).Sum(c => c.SpentMinor);
    public long LeftToSpendMinor => BudgetedMinor - SpentMinor;
    public long NetMinor => IncomeMinor - SpentMinor;

    /// <summary>At least one Cap is set and no money was spent outside one.</summary>
    public bool IsFullyBudgeted =>
        Groups.SelectMany(g => g.Categories).Any(c => c.HasBudget) && UnbudgetedSpentMinor == 0;

    /// <summary>At least one Cap is set and none is overspent.</summary>
    public bool NoneOver =>
        Groups.SelectMany(g => g.Categories).Any(c => c.HasBudget)
        && Groups.SelectMany(g => g.Categories).All(c => c.Status != BudgetStatus.Over);

    public static BudgetMonth Empty(int year, int month) => new(year, month, 0, 0, []);
}
