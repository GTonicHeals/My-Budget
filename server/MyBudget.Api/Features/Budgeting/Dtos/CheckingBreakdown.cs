namespace MyBudget.Features.Budgeting.Dtos;

/// <summary>
/// The components behind the Checking (spendable) balance, in minor units, so a page can show the
/// breakdown and the resulting balance from one call. <see cref="CheckingMinor"/> is the single
/// definition: lifetime income, minus lifetime expense, minus net cash moved into savings goals.
/// </summary>
public readonly record struct CheckingBreakdown(long IncomeMinor, long ExpenseMinor, long NetToSavingsMinor)
{
    public long CheckingMinor => IncomeMinor - ExpenseMinor - NetToSavingsMinor;
}

/// <summary>Lifetime income and expense totals over standard (non-transfer) transactions, in minor units.</summary>
public readonly record struct LifetimeTotals(long IncomeMinor, long ExpenseMinor);
