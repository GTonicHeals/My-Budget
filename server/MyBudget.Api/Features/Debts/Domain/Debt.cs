using MyBudget.Data;
using MyBudget.Features.Sharing.Domain;

namespace MyBudget.Features.Debts.Domain;

/// <summary>
/// A tracked liability, conceptually a negative savings goal. <see cref="CurrentBalanceMinor"/> is the
/// amount still owed and is kept in lock-step with the <see cref="DebtPayment"/> ledger (both updated in
/// the same SaveChanges, so they never drift); <see cref="OriginalPrincipalMinor"/> is the starting
/// balance, used only to show payoff progress. Amounts are integer minor units (cents).
/// </summary>
public class Debt
{
    public int Id { get; set; }
    public string UserId { get; set; } = default!;

    public string Name { get; set; } = default!;

    /// <summary>The balance owed when tracking began: the denominator for payoff progress.</summary>
    public long OriginalPrincipalMinor { get; set; }

    /// <summary>The amount still owed today. Decreases as payments are recorded; floored at 0.</summary>
    public long CurrentBalanceMinor { get; set; }

    public string Currency { get; set; } = "CAD";
    public bool IsArchived { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    public AppUser User { get; set; } = default!;
    public ICollection<DebtPayment> Payments { get; set; } = [];
    public ICollection<DebtMember> Members { get; set; } = [];
}
