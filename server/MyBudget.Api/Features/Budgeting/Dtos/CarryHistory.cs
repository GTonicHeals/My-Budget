using MyBudget.Features.Budgeting.Domain;

namespace MyBudget.Features.Budgeting.Dtos
{
    public sealed record YearMonth(int Year, int Month);

    /// <summary>One past month for the Carry-over picker. LeftoverMinor = (BudgetMinor ?? 0) - SpentMinor.</summary>
    public sealed record CarryHistoryMonth(
        int Year, int Month, long? BudgetMinor, long SpentMinor, long LeftoverMinor, bool HasBudget, bool CarryOn);

    public sealed record CarryPick(int Year, int Month, CarryMonthTreatment Treatment);

    /// <summary>What the picker should show when it opens.</summary>
    public sealed record CarryPrefill(
        CarryOverMode Mode, YearMonth Start, bool KeepStart, YearMonth? RangeFrom, YearMonth? RangeTo,
        IReadOnlyList<CarryPick> Picks, IReadOnlyList<CarryHistoryMonth> PickFacts,
        IReadOnlyList<CarryHistoryMonth> AutoMonths);

    public sealed record CarryHistory(
        IReadOnlyList<CarryHistoryMonth> Months, bool HasOlder, CarryPrefill Prefill);

    public sealed record SaveCarryPlan(
        int CategoryId, int Year, int Month, CarryOverMode Mode, YearMonth? RangeFrom, YearMonth? RangeTo,
        IReadOnlyList<CarryPick> Months, decimal Limit, bool KeepStart);
}
