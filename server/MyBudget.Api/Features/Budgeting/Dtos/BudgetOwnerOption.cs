namespace MyBudget.Features.Budgeting.Dtos;

/// <summary>
/// One selectable Budget owner in the Budgets page view switcher. <see cref="IsSelf"/> marks the viewer's
/// own budget; <see cref="CanEdit"/> is true for it and for an owner whose share grants Editor (or Owner).
/// </summary>
public sealed record BudgetOwnerOption(string OwnerUserId, string Label, bool IsSelf, bool CanEdit);
