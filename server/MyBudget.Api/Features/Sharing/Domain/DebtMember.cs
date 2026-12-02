using MyBudget.Data;
using MyBudget.Features.Debts.Domain;

namespace MyBudget.Features.Sharing.Domain;

/// <summary>
/// A user who has been granted access to a debt. Mirrors <see cref="SavingsAccountMember"/>: the owner
/// (<see cref="Debt.UserId"/>) has no row here.
/// </summary>
public sealed class DebtMember
{
    public int DebtId { get; set; }
    public string UserId { get; set; } = default!;

    public DebtRole Role { get; set; } = DebtRole.Editor;
    public DateTimeOffset GrantedAt { get; set; }

    public Debt Debt { get; set; } = default!;
    public AppUser User { get; set; } = default!;
}

/// <summary>
/// Role on a shared debt. An <see cref="Editor"/> may record payments; a <see cref="Viewer"/> sees the
/// balance read-only. <see cref="Owner"/> is reserved.
/// </summary>
public enum DebtRole
{
    Viewer = 0,
    Editor = 1,
    Owner = 2,
}
