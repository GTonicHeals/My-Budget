using MyBudget.Data;
using MyBudget.Features.Savings.Domain;

namespace MyBudget.Features.Sharing.Domain;

/// <summary>
/// A user who has been granted access to a savings goal. The goal's owner is <see cref="SavingsAccount.UserId"/>
/// and has no row here. Access is "owner, or a member row exists"; changes additionally require
/// <see cref="SavingsAccountRole.Editor"/>.
/// </summary>
public sealed class SavingsAccountMember
{
    public int SavingsAccountId { get; set; }
    public string UserId { get; set; } = default!;

    public SavingsAccountRole Role { get; set; } = SavingsAccountRole.Editor;
    public DateTimeOffset GrantedAt { get; set; }

    /// <summary>The invitation that produced this membership, if any.</summary>
    public Guid? GrantedViaInvitationId { get; set; }

    public SavingsAccount SavingsAccount { get; set; } = default!;
    public AppUser User { get; set; } = default!;
}

/// <summary>
/// Role on a shared savings goal. An <see cref="Editor"/> may adjust the balance and transfer in or out; a
/// <see cref="Viewer"/> sees balance, target and history. <see cref="Owner"/> is reserved. Numeric values
/// mirror <see cref="BudgetRole"/> and <see cref="DebtRole"/>.
/// </summary>
public enum SavingsAccountRole
{
    Viewer = 0,
    Editor = 1,
    Owner = 2,
}
