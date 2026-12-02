using MyBudget.Data;

namespace MyBudget.Features.Sharing.Domain;

/// <summary>Lifecycle of a <see cref="JointBudget"/>. Rows are deleted on decline, cancel or leave, so only these exist.</summary>
public enum JointBudgetStatus
{
    Proposed = 0,
    Active = 1,
}

/// <summary>
/// A joint budget: once Active, the <see cref="PartnerUserId"/> works inside the <see cref="LedgerUserId"/>'s
/// budget by default. A user is in at most one row on each side (unique indexes); the cross-side rule is
/// enforced in the service.
/// </summary>
public sealed class JointBudget
{
    public int Id { get; set; }
    public string LedgerUserId { get; set; } = default!;
    public string PartnerUserId { get; set; } = default!;
    public string ProposedByUserId { get; set; } = default!;
    public JointBudgetStatus Status { get; set; }
    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>When the partner accepted; null while still Proposed.</summary>
    public DateTimeOffset? AcceptedAt { get; set; }

    public AppUser LedgerUser { get; set; } = default!;
    public AppUser PartnerUser { get; set; } = default!;
    public AppUser ProposedByUser { get; set; } = default!;
}
