using System.Security.Claims;
using MyBudget.Features.Sharing.Domain;
using MyBudget.Features.Sharing.Services;

namespace MyBudget.Api;

public static partial class ApiEndpoints
{
    // Family hub. Every handler is requester-scoped by the principal; SharingService enforces owner-only
    // access (a non-owner write returns false, mapped to 403). The invite email's accept link points at the
    // server-rendered /Account/Invitations/Accept page.
    private static void MapFamily(RouteGroupBuilder api)
    {
        var family = api.MapGroup("/family");

        // The whole hub for the signed-in owner, including their joint budget (null when none) and the confirmed
        // family partners they could propose one to.
        family.MapGet("", async (ClaimsPrincipal user, ISharingService sharing, IJointBudgetService joint, CancellationToken ct) =>
        {
            var uid = UserId(user);
            var members = await sharing.GetMembersAsync(uid, ct);
            var pending = await sharing.GetPendingInvitesAsync(uid, ct);
            var owned = await sharing.GetOwnedResourcesAsync(uid, ct);
            var state = await joint.GetStateAsync(uid, ct);
            var candidates = await joint.GetCandidatesAsync(uid, ct);

            return Results.Ok(new FamilyState(
                members.Select(m => new FamilyMember(
                    m.MemberUserId, m.MemberDisplay, m.BudgetRole,
                    m.SharedSavingsAccounts.Select(s => new FamilySharedSavings(s.SavingsAccountId, s.Name, s.Role)).ToList(),
                    m.SharedDebts.Select(d => new FamilySharedDebt(d.DebtId, d.Name)).ToList(),
                    m.MemberSince)).ToList(),
                pending.Select(p => new FamilyPendingInvite(p.InvitationId, p.InviteeEmail, p.ResourceType, p.ExpiresAt)).ToList(),
                owned.Where(r => r.ResourceType == ResourceType.SavingsAccount).Select(r => new FamilyResource(r.ResourceId, r.Name)).ToList(),
                owned.Where(r => r.ResourceType == ResourceType.Debt).Select(r => new FamilyResource(r.ResourceId, r.Name)).ToList(),
                state is null ? null : new FamilyJoint(state.Id, state.Status.ToString(), state.LedgerIsMine, state.PartnerName,
                    state.ProposedByMe, state.PersonalRecurringCount, state.PersonalTransactionCountThisMonth),
                candidates.Select(c => new FamilyJointCandidate(c.UserId, c.Name)).ToList()));
        });

        MapFamilyJoint(family);

        // Invite a family member to the whole budget (Editor by default; demote from the Members card later).
        family.MapPost("/invite", async (InviteRequest req, HttpContext http, ClaimsPrincipal user,
            ISharingService sharing, CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(req.Email))
                return Results.BadRequest("Enter an email address.");
            // {token} stays literal for the service to substitute with the per-invite raw token.
            var acceptUrl = $"{http.Request.Scheme}://{http.Request.Host}/Account/Invitations/Accept?token={{token}}";
            var result = await sharing.CreateBudgetInvitationAsync(UserId(user), req.Email.Trim(), BudgetRole.Editor, acceptUrl, ct);
            return Results.Ok(new InviteResponse(result.Status.ToString()));
        }).AddEndpointFilter<AntiforgeryFilter>();

        family.MapPost("/budget-role", async (BudgetRoleRequest req, ClaimsPrincipal user,
            ISharingService sharing, CancellationToken ct) =>
        {
            var ok = await sharing.UpdateBudgetShareRoleAsync(UserId(user), req.MemberUserId, req.Role, ct);
            return ok ? Results.NoContent() : Results.StatusCode(StatusCodes.Status403Forbidden);
        }).AddEndpointFilter<AntiforgeryFilter>();

        family.MapPost("/budget-revoke", async (MemberRequest req, ClaimsPrincipal user,
            ISharingService sharing, CancellationToken ct) =>
        {
            var ok = await sharing.RevokeBudgetMemberAsync(UserId(user), req.MemberUserId, ct);
            return ok ? Results.NoContent() : Results.StatusCode(StatusCodes.Status403Forbidden);
        }).AddEndpointFilter<AntiforgeryFilter>();

        family.MapPost("/savings-grant", async (SavingsGrantRequest req, ClaimsPrincipal user,
            ISharingService sharing, CancellationToken ct) =>
        {
            var status = await sharing.GrantSavingsToPartnerAsync(UserId(user), req.SavingsAccountId, req.MemberUserId, req.Role, ct);
            return Results.Ok(new GrantResponse(status.ToString()));
        }).AddEndpointFilter<AntiforgeryFilter>();

        family.MapPost("/savings-role", async (SavingsRoleRequest req, ClaimsPrincipal user,
            ISharingService sharing, CancellationToken ct) =>
        {
            var ok = await sharing.UpdateSavingsShareRoleAsync(UserId(user), req.SavingsAccountId, req.MemberUserId, req.Role, ct);
            return ok ? Results.NoContent() : Results.StatusCode(StatusCodes.Status403Forbidden);
        }).AddEndpointFilter<AntiforgeryFilter>();

        family.MapPost("/savings-revoke", async (SavingsRevokeRequest req, ClaimsPrincipal user,
            ISharingService sharing, CancellationToken ct) =>
        {
            var ok = await sharing.RevokeMemberAsync(UserId(user), req.SavingsAccountId, req.MemberUserId, ct);
            return ok ? Results.NoContent() : Results.StatusCode(StatusCodes.Status403Forbidden);
        }).AddEndpointFilter<AntiforgeryFilter>();

        family.MapPost("/debt-grant", async (DebtGrantRequest req, ClaimsPrincipal user,
            ISharingService sharing, CancellationToken ct) =>
        {
            var status = await sharing.GrantDebtToPartnerAsync(UserId(user), req.DebtId, req.MemberUserId, ct);
            return Results.Ok(new GrantResponse(status.ToString()));
        }).AddEndpointFilter<AntiforgeryFilter>();

        family.MapPost("/debt-revoke", async (DebtRevokeRequest req, ClaimsPrincipal user,
            ISharingService sharing, CancellationToken ct) =>
        {
            var ok = await sharing.RevokeDebtMemberAsync(UserId(user), req.DebtId, req.MemberUserId, ct);
            return ok ? Results.NoContent() : Results.StatusCode(StatusCodes.Status403Forbidden);
        }).AddEndpointFilter<AntiforgeryFilter>();

        // Cancel a pending invitation. Only budget invitations exist (a savings goal is granted directly,
        // never by email), so any other resource type is refused like any other failed owner-only write.
        family.MapPost("/invite-cancel", async (InviteCancelRequest req, ClaimsPrincipal user,
            ISharingService sharing, CancellationToken ct) =>
        {
            var ok = req.ResourceType == ResourceType.Budget
                && await sharing.RevokeBudgetInvitationAsync(UserId(user), req.InvitationId, ct);
            return ok ? Results.NoContent() : Results.StatusCode(StatusCodes.Status403Forbidden);
        }).AddEndpointFilter<AntiforgeryFilter>();
    }
}
