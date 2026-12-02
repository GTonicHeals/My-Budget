using MyBudget.Data;
using MyBudget.Features.Sharing.Domain;

namespace MyBudget.Features.Savings.Domain;

/// <summary>
/// A savings goal (e.g. "Emergency fund", "Vacation"). <see cref="CurrentBalanceMinor"/> is a denormalised
/// running total kept in lock-step with the <see cref="SavingsContribution"/> ledger (both updated in the
/// same SaveChanges, so they never drift); the contributions are the audit trail. Amounts are integer
/// minor units (cents).
/// </summary>
public class SavingsAccount
{
    public int Id { get; set; }
    public string UserId { get; set; } = default!;

    public string Name { get; set; } = default!;
    public long? TargetAmountMinor { get; set; }
    public long CurrentBalanceMinor { get; set; }
    public string Currency { get; set; } = "CAD";
    public bool IsArchived { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    public AppUser User { get; set; } = default!;
    public ICollection<SavingsContribution> Contributions { get; set; } = [];
    public ICollection<SavingsAccountMember> Members { get; set; } = [];
}
