using MyBudget.Features.Budgeting.Domain;

namespace MyBudget.Features.Budgeting.Dtos;

/// <summary>
/// What a caller may do with a user's ledger (joint budget). The owner always has <see cref="Edit"/>;
/// a <see cref="Sharing.Domain.BudgetShare"/> Editor/Owner member has Edit, a Viewer member
/// <see cref="Read"/>, anyone else <see cref="None"/>.
/// </summary>
public enum LedgerAccess { None = 0, Read = 1, Edit = 2 }

/// <summary>
/// One ledger row plus who logged it: <see cref="LoggedBy"/> is null for the owner's own rows, "You" when
/// the viewer logged it, else the logger's display name (or "Partner"), never an email.
/// </summary>
public sealed record LedgerRow(Transaction Transaction, string? LoggedBy);
