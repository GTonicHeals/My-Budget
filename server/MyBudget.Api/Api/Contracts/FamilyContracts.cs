using MyBudget.Features.Sharing.Domain;

namespace MyBudget.Api;

// Request/response records for the family hub. Property names are the wire contract (camelCase JSON,
// enums as their names) and must match src/api/types.ts and src/api/familyQueries.ts.

/// <summary>The whole hub for the signed-in owner: family members, pending invites, and grantable goals and debts.</summary>
public sealed record FamilyState(
    IReadOnlyList<FamilyMember> Members,
    IReadOnlyList<FamilyPendingInvite> Pending,
    IReadOnlyList<FamilyResource> OwnedSavings,
    IReadOnlyList<FamilyResource> OwnedDebts,
    FamilyJoint? Joint = null,
    IReadOnlyList<FamilyJointCandidate>? JointCandidates = null);

/// <summary>The caller's joint budget (either side). Names only, never an email.</summary>
public sealed record FamilyJoint(int Id, string Status, bool LedgerIsMine, string PartnerName, bool ProposedByMe,
    int PersonalRecurringCount, int PersonalTransactionCountThisMonth);

/// <summary>A family member the caller can propose a joint budget to (display name or "Partner").</summary>
public sealed record FamilyJointCandidate(string UserId, string Name);

public sealed record JointProposeRequest(string PartnerUserId, bool UseMyBudget);
public sealed record JointImportResponse(int Count);
public sealed record JointImportTransactionsRequest(DateOnly Since);

/// <summary>One family member and everything they can currently access (budget role, goals and debts).</summary>
public sealed record FamilyMember(
    string MemberUserId, string MemberDisplay, BudgetRole? BudgetRole,
    IReadOnlyList<FamilySharedSavings> SharedSavings,
    IReadOnlyList<FamilySharedDebt> SharedDebts,
    DateTimeOffset MemberSince);

public sealed record FamilySharedSavings(int SavingsAccountId, string Name, SavingsAccountRole Role);
public sealed record FamilySharedDebt(int DebtId, string Name);
public sealed record FamilyPendingInvite(Guid InvitationId, string InviteeEmail, ResourceType ResourceType, DateTimeOffset ExpiresAt);
public sealed record FamilyResource(int ResourceId, string Name);

public sealed record InviteRequest(string Email);
/// <summary>Echoes the <c>CreateInvitationStatus</c> name so the SPA can pick the right toast.</summary>
public sealed record InviteResponse(string Status);
public sealed record BudgetRoleRequest(string MemberUserId, BudgetRole Role);
public sealed record MemberRequest(string MemberUserId);
public sealed record SavingsGrantRequest(int SavingsAccountId, string MemberUserId, SavingsAccountRole Role);
public sealed record SavingsRoleRequest(int SavingsAccountId, string MemberUserId, SavingsAccountRole Role);
public sealed record SavingsRevokeRequest(int SavingsAccountId, string MemberUserId);
public sealed record DebtGrantRequest(int DebtId, string MemberUserId);
public sealed record DebtRevokeRequest(int DebtId, string MemberUserId);
/// <summary>Echoes the <c>GrantAccessStatus</c> name for the SPA's toast.</summary>
public sealed record GrantResponse(string Status);
public sealed record InviteCancelRequest(Guid InvitationId, ResourceType ResourceType);

public sealed record NotificationsResponse(int Unread, IReadOnlyList<NotificationDto> Items);
public sealed record NotificationDto(int Id, string Kind, string Text, DateTimeOffset CreatedAt, bool Read);
/// <summary><c>Ids</c> null marks every unread notification read.</summary>
public sealed record MarkNotificationsReadRequest(int[]? Ids);
