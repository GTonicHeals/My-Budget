using MyBudget.Data;

namespace MyBudget.Features.Sharing.Domain;

/// <summary>
/// A single "share my entire budget with this user" grant. Budgets are shared at the user-pair grain,
/// not per category or month. A row here means <see cref="MemberUserId"/> can see and act on every
/// budget owned by <see cref="OwnerUserId"/>.
/// </summary>
public sealed class BudgetShare
{
    public string OwnerUserId { get; set; } = default!;
    public string MemberUserId { get; set; } = default!;

    public BudgetRole Role { get; set; }
    public DateTimeOffset GrantedAt { get; set; }

    /// <summary>The invitation that produced this share, kept for audit.</summary>
    public Guid? GrantedViaInvitationId { get; set; }

    public AppUser Owner { get; set; } = default!;
    public AppUser Member { get; set; } = default!;
}

/// <summary>
/// Role on a shared budget. An <see cref="Editor"/> may modify caps; a <see cref="Viewer"/> sees progress
/// without write access. <see cref="Owner"/> is reserved: the budget owner has implicit full access and
/// holds no row.
/// </summary>
public enum BudgetRole
{
    Viewer = 0,
    Editor = 1,
    Owner = 2,
}
