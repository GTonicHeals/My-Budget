using MyBudget.Features.Sharing.Domain;

namespace MyBudget.Features.Sharing.Dtos;

public enum CreateInvitationStatus
{
    Sent,
    InvalidEmail,
    CannotInviteSelf,
    AlreadyMember,
    AlreadyInvited,
    EmailDeliveryFailed,
}

public enum AcceptInvitationStatus
{
    Accepted,
    InvalidToken,
    Expired,
    Revoked,
    AlreadyAccepted,
    EmailMismatch,
    AlreadyMember,
}

public sealed record CreateInvitationResult(CreateInvitationStatus Status, Guid? InvitationId = null);

/// <summary>Result of accepting a budget invitation. No resource payload: the share covers all of the inviter's budgets.</summary>
public sealed record AcceptBudgetInvitationResult(AcceptInvitationStatus Status);

/// <summary>
/// One (resource, granted-user) pair currently shared out by the requester. Budget rows carry the budget
/// role; savings goal rows carry <see cref="SavingsRole"/>.
/// </summary>
public sealed record ActiveShareGrant(
    ResourceType ResourceType,
    int ResourceId,
    string ResourceName,
    string MemberUserId,
    string? MemberEmail,
    DateTimeOffset GrantedAt,
    BudgetRole Role,
    string? MemberDisplayName = null,
    SavingsAccountRole? SavingsRole = null)
{
    /// <summary>The label the UI should render for the member. Prefers display name, then email, then user id.</summary>
    public string MemberDisplay => MemberDisplayName ?? MemberEmail ?? MemberUserId;
}

/// <summary>One pending budget invitation in the hub.</summary>
public sealed record PendingInviteSummary(
    ResourceType ResourceType,
    int ResourceId,
    string ResourceName,
    Guid InvitationId,
    string InviteeEmail,
    DateTimeOffset CreatedAt,
    DateTimeOffset ExpiresAt);

/// <summary>A savings goal or debt the requester owns and can therefore grant to a family member.</summary>
public sealed record ShareableResource(ResourceType ResourceType, int ResourceId, string Name);

/// <summary>
/// One family member with everything they can currently access: budget role, savings goals and debts.
/// Aggregates the flat <see cref="ActiveShareGrant"/> rows so the UI renders one row per member.
/// </summary>
public sealed record MemberSummary(
    string MemberUserId,
    string? MemberEmail,
    BudgetRole? BudgetRole,
    IReadOnlyList<SharedSavingsAccount> SharedSavingsAccounts,
    IReadOnlyList<SharedDebt> SharedDebts,
    DateTimeOffset MemberSince,
    string? MemberDisplayName = null)
{
    /// <summary>The label the UI should render for the member. Prefers display name, then email, then user id.</summary>
    public string MemberDisplay => MemberDisplayName ?? MemberEmail ?? MemberUserId;
}

public sealed record SharedSavingsAccount(int SavingsAccountId, string Name, SavingsAccountRole Role);

public sealed record SharedDebt(int DebtId, string Name);

/// <summary>Outcome of the direct grant-to-family-member flow (no email).</summary>
public enum GrantAccessStatus
{
    Granted,
    AlreadyHasAccess,
    /// <summary>The target user isn't a family member yet and must be invited to the budget first.</summary>
    NotAPartner,
    NotOwner,
    AccountNotFound,
}
