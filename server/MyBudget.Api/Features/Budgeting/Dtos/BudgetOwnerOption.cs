namespace MyBudget.Features.Budgeting.Dtos;

/// <summary>
/// One selectable Budget owner in the Budgets page view switcher. <see cref="IsSelf"/> marks the viewer's
/// own budget. In this slice the viewer is the only owner, so <see cref="CanEdit"/> is always true.
/// </summary>
public sealed record BudgetOwnerOption(string OwnerUserId, string Label, bool IsSelf, bool CanEdit);
