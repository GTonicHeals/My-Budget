using MyBudget.Features.Budgeting.Domain;

namespace MyBudget.Features.Budgeting.Dtos;

/// <summary>
/// One row of a monthly budget report: actual spend vs the Cap for a category.
/// <para>
/// <see cref="TemplateLimitMinor"/> is the stored baseline Cap (what the Budgets page edits).
/// <see cref="CarryOverMinor"/> is the signed surplus rolled in from prior months (0 when the
/// Cap has Carry-over disabled or no history). <see cref="LimitMinor"/> is the <em>effective</em>
/// Cap actually in force this month (template + Carry-over, floored at 0); progress, "remaining"
/// and over-budget all measure against it.
/// </para>
/// <para>
/// Weekly view (only for <see cref="ShowWeekly"/> categories in the <em>current</em> month with a Cap):
/// <see cref="PerWeekMinor"/> is the flat cap × 7 ÷ days-in-month equivalent,
/// <see cref="WeekAllowanceMinor"/> this ISO week's share of what was left at the week's start and
/// <see cref="WeekSpentMinor"/> what has gone out this week. The allowance is
/// <see cref="WeekStartLeftMinor"/> spread over <see cref="WeekStartDaysLeft"/> times the week's days.
/// <see cref="AheadOfPace"/> is week-relative and null when there is no badge to show. See <c>WeeklyAllowance</c>.
/// </para>
/// </summary>
public sealed record CategorySpendRow(
    int CategoryId,
    string CategoryName,
    CategoryKind Kind,
    long SpentMinor,
    long? TemplateLimitMinor,
    bool CarryOverEnabled = false,
    long CarryOverMinor = 0,
    string? ColorHex = null,
    long DefaultBudgetMinor = 0,
    bool IsFromDefault = false,
    bool ShowWeekly = false,
    long WeekSpentMinor = 0,
    long? PerWeekMinor = null,
    long? WeekAllowanceMinor = null,
    bool? AheadOfPace = null,
    long? WeekStartLeftMinor = null,
    int? WeekStartDaysLeft = null)
{
    /// <summary>Effective monthly Cap after Carry-over; equals the template when Carry-over is off.</summary>
    public long? LimitMinor =>
        TemplateLimitMinor is null ? null : Math.Max(0, TemplateLimitMinor.Value + CarryOverMinor);
}
