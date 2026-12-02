using MyBudget.Features.Sharing.Domain;
using MyBudget.Features.Sharing.Dtos;

namespace MyBudget.Features.Sharing.Services;

/// <summary>
/// Owner-driven sharing. The whole budget is shared by email invitation: the invitee follows a
/// single-use link whose token only ever exists in plaintext inside the email, and accepting it inserts
/// one <see cref="BudgetShare"/> row at the invited role. A savings goal or debt is granted directly to
/// an existing family member (no email). Owner-only operations return false (or a status) instead of
/// changing anything when the requester is not the owner.
/// </summary>
public interface ISharingService
{
    /// <summary>
    /// Sends an invitation email granting future access to <em>all</em> budgets the inviter owns. There
    /// is no per-resource selection; sharing is per user pair. The invitation is saved even when the
    /// mail cannot be delivered (status <see cref="CreateInvitationStatus.EmailDeliveryFailed"/>).
    /// </summary>
    /// <param name="acceptUrlTemplate">URL with a literal "{token}" placeholder, replaced with the raw
    /// token before mailing.</param>
    Task<CreateInvitationResult> CreateBudgetInvitationAsync(
        string inviterUserId,
        string inviteeEmail,
        BudgetRole grantedRole,
        string acceptUrlTemplate,
        CancellationToken ct = default);

    /// <summary>
    /// Validates a budget-invitation token, enforces that the signed-in user's email matches the invite's
    /// recipient, and on success inserts a single <see cref="BudgetShare"/> at the role baked into the invite.
    /// </summary>
    Task<AcceptBudgetInvitationResult> AcceptBudgetInvitationAsync(
        string acceptingUserId,
        string rawToken,
        CancellationToken ct = default);

    /// <summary>Inviter-only: cancels a pending invitation so its link stops working immediately.</summary>
    Task<bool> RevokeBudgetInvitationAsync(
        string requesterUserId,
        Guid invitationId,
        CancellationToken ct = default);

    /// <summary>Owner-only: removes the entire (owner, member) budget share.</summary>
    Task<bool> RevokeBudgetMemberAsync(
        string requesterUserId,
        string memberUserId,
        CancellationToken ct = default);

    /// <summary>
    /// Owner-only: changes the role on an existing <see cref="BudgetShare"/>, in place. No email is sent.
    /// False if the requester holds no such share to give, or the new role is not Viewer or Editor.
    /// </summary>
    Task<bool> UpdateBudgetShareRoleAsync(
        string requesterUserId,
        string memberUserId,
        BudgetRole newRole,
        CancellationToken ct = default);

    /// <summary>
    /// One row per family member the requester shares anything with, aggregating budget role, savings
    /// goals and debts. Used by the Members card on the family page.
    /// </summary>
    Task<IReadOnlyList<MemberSummary>> GetMembersAsync(
        string requesterUserId,
        CancellationToken ct = default);

    /// <summary>
    /// Directly grants <paramref name="memberUserId"/> a savings goal owned by the requester, with no email.
    /// Allowed only for an existing family member (see <see cref="PartnershipPolicy"/>). The role is clamped
    /// to Viewer or Editor (default Editor).
    /// </summary>
    Task<GrantAccessStatus> GrantSavingsToPartnerAsync(
        string requesterUserId,
        int savingsAccountId,
        string memberUserId,
        SavingsAccountRole role = SavingsAccountRole.Editor,
        CancellationToken ct = default);

    /// <summary>Owner-only: changes the role on an existing goal member in place. False for a non-owner,
    /// a missing member row, or a role other than Viewer or Editor.</summary>
    Task<bool> UpdateSavingsShareRoleAsync(
        string requesterUserId,
        int savingsAccountId,
        string memberUserId,
        SavingsAccountRole newRole,
        CancellationToken ct = default);

    /// <summary>Owner-only: removes a goal member, immediately ending their access.</summary>
    Task<bool> RevokeMemberAsync(
        string requesterUserId,
        int savingsAccountId,
        string memberUserId,
        CancellationToken ct = default);

    /// <summary>Directly grants <paramref name="memberUserId"/> a debt owned by the requester, with the same
    /// family-member precondition as <see cref="GrantSavingsToPartnerAsync"/>.</summary>
    Task<GrantAccessStatus> GrantDebtToPartnerAsync(
        string requesterUserId,
        int debtId,
        string memberUserId,
        CancellationToken ct = default);

    /// <summary>Owner-only: removes a debt member, ending their access.</summary>
    Task<bool> RevokeDebtMemberAsync(
        string requesterUserId,
        int debtId,
        string memberUserId,
        CancellationToken ct = default);

    /// <summary>Pending budget invitations sent by the requester.</summary>
    Task<IReadOnlyList<PendingInviteSummary>> GetPendingInvitesAsync(
        string requesterUserId,
        CancellationToken ct = default);

    /// <summary>The savings goals and debts the requester owns (unarchived) and can grant.</summary>
    Task<IReadOnlyList<ShareableResource>> GetOwnedResourcesAsync(
        string requesterUserId,
        CancellationToken ct = default);
}
