using MyBudget.Data;

namespace MyBudget.Features.Savings.Domain;

/// <summary>Where a <see cref="SavingsContribution"/> came from.</summary>
public enum SavingsContributionSource
{
    /// <summary>A manual deposit or withdrawal entered by the user.</summary>
    Manual = 0,
    /// <summary>An automatic allocation diverted from a generated recurring paycheck.</summary>
    Paycheck = 1,
    /// <summary>One leg of a transfer between Checking and a goal, or between two goals.</summary>
    Transfer = 2,
    /// <summary>A manual allocation from a specific logged income transaction.</summary>
    IncomeAllocation = 3,
    /// <summary>A withdrawal that funds a logged expense. Part of the contract enum; nothing writes it yet.</summary>
    Spend = 4,
    /// <summary>
    /// A true-up posted by the reconcile flow to bring the goal's balance in line with reality. Signed
    /// (positive when the real balance was higher, negative when lower). It is not a Checking movement.
    /// </summary>
    Reconciliation = 5,
}

/// <summary>
/// A single movement into (or out of) a savings goal. Positive amounts are deposits, negative are
/// withdrawals. These rows are the audit trail behind <see cref="SavingsAccount.CurrentBalanceMinor"/>.
/// Amount is integer minor units (cents).
/// </summary>
public class SavingsContribution
{
    public int Id { get; set; }
    public string UserId { get; set; } = default!;
    public int SavingsAccountId { get; set; }

    public long AmountMinor { get; set; }
    public DateOnly Date { get; set; }
    public SavingsContributionSource Source { get; set; }
    public string? Note { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    // Linkage for richer history (informational; not enforced as FKs to avoid cascade cycles):
    // the other goal in a Transfer, and the income transaction an IncomeAllocation drew from.
    public int? CounterpartyAccountId { get; set; }
    public int? SourceTransactionId { get; set; }

    /// <summary>
    /// Joint budget: the budget owner whose Checking this leg moves. Null = <see cref="UserId"/>. Differs from
    /// UserId when a partner allocates into their own savings from the joint budget. Set null if that user is deleted.
    /// </summary>
    public string? LedgerUserId { get; set; }

    /// <summary>
    /// Joint budget backfill: set on the partner's personal income-allocation legs that an import moved onto the
    /// budget owner's Checking (with <see cref="LedgerUserId"/>), so leaving or revoking can put them back. Indexed, no FK.
    /// </summary>
    public int? ImportedViaJointBudgetId { get; set; }

    public SavingsAccount SavingsAccount { get; set; } = default!;
    public AppUser User { get; set; } = default!;
}
