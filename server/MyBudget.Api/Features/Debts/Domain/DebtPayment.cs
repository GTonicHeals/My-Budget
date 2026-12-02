using MyBudget.Data;

namespace MyBudget.Features.Debts.Domain;

/// <summary>Where a <see cref="DebtPayment"/> came from.</summary>
public enum DebtPaymentSource
{
    /// <summary>A manual payment entered by the user.</summary>
    Manual = 0,
    /// <summary>An automatic payoff diverted from a generated recurring paycheck.</summary>
    Paycheck = 1,
    /// <summary>
    /// A true-up posted by the reconcile flow to bring the debt's balance in line with reality. The stored
    /// amount is signed for these rows: positive reduced the balance, negative raised it. It moves no
    /// real cash, so it posts no mirror transaction.
    /// </summary>
    Reconciliation = 2,
}

/// <summary>
/// A single payment made against a <see cref="Debt"/>. Amounts are positive minor units that reduce the
/// remaining balance; these rows are the audit trail behind <see cref="Debt.CurrentBalanceMinor"/>.
/// (Exception: a <see cref="DebtPaymentSource.Reconciliation"/> row is signed.)
/// </summary>
public class DebtPayment
{
    public int Id { get; set; }
    public string UserId { get; set; } = default!;
    public int DebtId { get; set; }

    public long AmountMinor { get; set; }
    public DateOnly Date { get; set; }
    public DebtPaymentSource Source { get; set; }
    public string? Note { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    public Debt Debt { get; set; } = default!;
    public AppUser User { get; set; } = default!;
}
