using MyBudget.Common;

namespace MyBudget.Features.Budgeting.Dtos;

/// <summary>
/// One "Latte Factor" micro-habit: a low-cost, high-frequency expense (grouped by exact
/// <c>Description</c>). The service only reports the *observed* spend — monthly and annualised —
/// because the Insights page lets the user pick the projection horizon (1mo / 3mo / 6mo / 1yr /
/// 5yr), so the cash-vs-invested-at-5% growth is computed page-side from <see cref="MonthlyCostMinor"/>.
/// Money fields are integer minor units (cents); decimal accessors round-trip via <see cref="Money"/>.
/// </summary>
public sealed record MicroHabitDto(
    string Description,
    int Occurrences,
    long AverageCostMinor,
    long MonthlyCostMinor,
    long AnnualCostMinor)
{
    public decimal AverageCost => Money.FromMinor(AverageCostMinor);
    public decimal MonthlyCost => Money.FromMinor(MonthlyCostMinor);
    public decimal AnnualCost => Money.FromMinor(AnnualCostMinor);
}
