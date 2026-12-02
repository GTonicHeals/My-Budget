using System.Net.Mail;
using Microsoft.EntityFrameworkCore;
using MyBudget.Data;
using MyBudget.Features.Sharing.Domain;
using MyBudget.Features.Sharing.Dtos;

namespace MyBudget.Features.Sharing.Services;

/// <summary>
/// Token-based, email-mediated sharing of the whole budget, plus direct grants of a savings goal or debt
/// to an existing family member. See <see cref="ISharingService"/> for the contract. Token crypto lives
/// in <see cref="InvitationTokens"/>, email bodies in <see cref="InvitationEmailComposer"/>, and the
/// direct-grant partnership gate in <see cref="PartnershipPolicy"/>; this class orchestrates them and
/// owns the persistence. Default invitation expiry is 7 days from creation.
/// </summary>
public sealed class SharingService(
    IDbContextFactory<AppDbContext> dbFactory,
    IUserLookup userLookup,
    IAppEmailSender emailSender,
    ILogger<SharingService> logger,
    TimeProvider clock) : ISharingService
{
    private static readonly TimeSpan InvitationLifetime = TimeSpan.FromDays(7);

    public async Task<CreateInvitationResult> CreateBudgetInvitationAsync(
        string inviterUserId,
        string inviteeEmail,
        BudgetRole grantedRole,
        string acceptUrlTemplate,
        CancellationToken ct = default)
    {
        var normalisedEmail = NormaliseEmail(inviteeEmail);
        if (normalisedEmail is null)
            return new CreateInvitationResult(CreateInvitationStatus.InvalidEmail);
        // Defensive clamp on the role enum — the API exposes BudgetRole but a caller could
        // still cast an out-of-range value.
        if (grantedRole is not (BudgetRole.Viewer or BudgetRole.Editor))
            grantedRole = BudgetRole.Editor;

        await using var db = await dbFactory.CreateDbContextAsync(ct);

        var inviter = await userLookup.FindByIdAsync(inviterUserId);
        if (inviter?.Email is not null &&
            string.Equals(inviter.Email, normalisedEmail, StringComparison.OrdinalIgnoreCase))
        {
            return new CreateInvitationResult(CreateInvitationStatus.CannotInviteSelf);
        }

        // If a user with this email already has a share row from the inviter, bail out — the
        // invite would be redundant.
        var existingUser = await userLookup.FindByEmailAsync(normalisedEmail);
        if (existingUser is not null)
        {
            var alreadyShared = await db.BudgetShares
                .AnyAsync(s => s.OwnerUserId == inviterUserId && s.MemberUserId == existingUser.Id, ct);
            if (alreadyShared)
                return new CreateInvitationResult(CreateInvitationStatus.AlreadyMember);
        }

        var now = clock.GetUtcNow();
        // SQLite + EF can't translate the full IsActive predicate (multi-nullable comparisons),
        // so narrow to (inviter, email) via the index and apply IsActive in memory.
        var existingForEmail = await db.BudgetInvitations
            .Where(i => i.InviterUserId == inviterUserId && i.InviteeEmail == normalisedEmail)
            .ToListAsync(ct);
        if (existingForEmail.Any(i => i.IsActive(now)))
            return new CreateInvitationResult(CreateInvitationStatus.AlreadyInvited);

        var (rawToken, tokenHash) = InvitationTokens.Generate();
        var invitation = new BudgetInvitation
        {
            Id = Guid.NewGuid(),
            InviterUserId = inviterUserId,
            InviteeEmail = normalisedEmail,
            TokenHash = tokenHash,
            GrantedRole = grantedRole,
            CreatedAt = now,
            ExpiresAt = now + InvitationLifetime,
        };
        db.BudgetInvitations.Add(invitation);
        await db.SaveChangesAsync(ct);

        try
        {
            var email = InvitationEmailComposer.BudgetInvite(
                inviterDisplayName: inviter?.DisplayName ?? inviter?.Email ?? "Someone",
                grantedRole: grantedRole,
                acceptUrl: acceptUrlTemplate.Replace("{token}", Uri.EscapeDataString(rawToken)));
            await emailSender.SendAsync(normalisedEmail, email.Subject, email.Html, email.Text, ct);
        }
        catch (Exception ex)
        {
            // The invitee's address is personal data (often not a user at all), so it is never logged.
            logger.LogError(ex,
                "Failed to deliver budget sharing invitation {InvitationId} from {Inviter}",
                invitation.Id, inviterUserId);
            return new CreateInvitationResult(CreateInvitationStatus.EmailDeliveryFailed, invitation.Id);
        }

        return new CreateInvitationResult(CreateInvitationStatus.Sent, invitation.Id);
    }

    public async Task<AcceptBudgetInvitationResult> AcceptBudgetInvitationAsync(
        string acceptingUserId,
        string rawToken,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(rawToken))
            return new AcceptBudgetInvitationResult(AcceptInvitationStatus.InvalidToken);

        var tokenHash = InvitationTokens.Hash(rawToken);

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var invitation = await db.BudgetInvitations
            .FirstOrDefaultAsync(i => i.TokenHash == tokenHash, ct);
        if (invitation is null)
            return new AcceptBudgetInvitationResult(AcceptInvitationStatus.InvalidToken);

        if (invitation.RevokedAt is not null)
            return new AcceptBudgetInvitationResult(AcceptInvitationStatus.Revoked);
        if (invitation.AcceptedAt is not null)
            return new AcceptBudgetInvitationResult(AcceptInvitationStatus.AlreadyAccepted);
        var now = clock.GetUtcNow();
        if (invitation.ExpiresAt <= now)
            return new AcceptBudgetInvitationResult(AcceptInvitationStatus.Expired);

        var user = await userLookup.FindByIdAsync(acceptingUserId);
        if (user?.Email is null ||
            !string.Equals(user.Email, invitation.InviteeEmail, StringComparison.OrdinalIgnoreCase))
        {
            return new AcceptBudgetInvitationResult(AcceptInvitationStatus.EmailMismatch);
        }

        if (invitation.InviterUserId == acceptingUserId)
            return new AcceptBudgetInvitationResult(AcceptInvitationStatus.AlreadyMember);

        var existingShare = await db.BudgetShares.FirstOrDefaultAsync(
            s => s.OwnerUserId == invitation.InviterUserId && s.MemberUserId == acceptingUserId, ct);
        if (existingShare is not null)
        {
            invitation.AcceptedAt = now;
            invitation.AcceptedByUserId = acceptingUserId;
            await db.SaveChangesAsync(ct);
            return new AcceptBudgetInvitationResult(AcceptInvitationStatus.AlreadyMember);
        }

        try
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            db.BudgetShares.Add(new BudgetShare
            {
                OwnerUserId = invitation.InviterUserId,
                MemberUserId = acceptingUserId,
                Role = invitation.GrantedRole,
                GrantedAt = now,
                GrantedViaInvitationId = invitation.Id,
            });
            invitation.AcceptedAt = now;
            invitation.AcceptedByUserId = acceptingUserId;
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        catch (DbUpdateException)
        {
            // A parallel accept of the same link won the race (one share per owner and member pair). The
            // winner's transaction is the grant; this call reports the outcome without a second share.
            await using var check = await dbFactory.CreateDbContextAsync(ct);
            if (await check.BudgetShares.AnyAsync(
                    s => s.OwnerUserId == invitation.InviterUserId && s.MemberUserId == acceptingUserId, ct))
                return new AcceptBudgetInvitationResult(AcceptInvitationStatus.AlreadyMember);
            throw;
        }

        logger.LogInformation(
            "User {UserId} accepted budget share invitation {InvitationId} from {Owner} (role {Role})",
            acceptingUserId, invitation.Id, invitation.InviterUserId, invitation.GrantedRole);

        return new AcceptBudgetInvitationResult(AcceptInvitationStatus.Accepted);
    }

    public async Task<bool> RevokeBudgetInvitationAsync(
        string requesterUserId,
        Guid invitationId,
        CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var invitation = await db.BudgetInvitations
            .FirstOrDefaultAsync(i => i.Id == invitationId, ct);
        if (invitation is null || invitation.InviterUserId != requesterUserId)
            return false;
        if (invitation.AcceptedAt is not null || invitation.RevokedAt is not null)
            return false;

        invitation.RevokedAt = clock.GetUtcNow();
        await db.SaveChangesAsync(ct);
        return true;
    }

    /// <summary>
    /// Owner-only: removes the entire budget-sharing relationship with a member. The first
    /// argument is the owner; the third is the member to remove.
    /// </summary>
    public async Task<bool> RevokeBudgetMemberAsync(
        string requesterUserId,
        string memberUserId,
        CancellationToken ct = default)
    {
        if (requesterUserId == memberUserId)
            return false;

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var share = await db.BudgetShares
            .FirstOrDefaultAsync(s => s.OwnerUserId == requesterUserId && s.MemberUserId == memberUserId, ct);
        if (share is null)
            return false;

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        // Revoking the budget share also ends a joint budget on this ledger with this member (any status), so the
        // former partner keeps neither access nor notifications. An Active one sends the imported rows back first
        // and tells the member, exactly like a leave.
        var joint = await db.JointBudgets.FirstOrDefaultAsync(
            j => j.LedgerUserId == requesterUserId && j.PartnerUserId == memberUserId, ct);
        if (joint is not null)
        {
            if (joint.Status == JointBudgetStatus.Active)
            {
                await JointUnwind.SendBackAsync(db, joint, ct);
                BudgetNotificationRows.AddJointEvent(db, memberUserId, requesterUserId, requesterUserId,
                    BudgetNotificationKind.JointLeft, clock.GetUtcNow());
            }
            db.JointBudgets.Remove(joint);
        }

        db.BudgetShares.Remove(share);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        if (joint is not null)
            logger.LogInformation("Joint budget {JointBudgetId} {Action}", joint.Id, "ended by budget revoke");
        return true;
    }

    public async Task<bool> UpdateBudgetShareRoleAsync(
        string requesterUserId,
        string memberUserId,
        BudgetRole newRole,
        CancellationToken ct = default)
    {
        // Owner cannot demote themselves — the BudgetShare table only holds non-owner grants,
        // so a self-targeted call would always miss and return false, but spell out the intent.
        if (requesterUserId == memberUserId)
            return false;
        // The hub is the only caller and constrains the picker to {Editor, Viewer}, but a
        // defensive clamp here keeps the table free of out-of-range integers if someone bypasses
        // the UI (e.g. via a future direct API).
        if (newRole is not (BudgetRole.Viewer or BudgetRole.Editor))
            return false;

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var share = await db.BudgetShares
            .FirstOrDefaultAsync(s => s.OwnerUserId == requesterUserId && s.MemberUserId == memberUserId, ct);
        if (share is null)
            return false;

        // The Active joint partner needs Editor: a demotion would silently take their writes away (leave or revoke instead).
        if (newRole == BudgetRole.Viewer && await db.JointBudgets.AnyAsync(j => j.LedgerUserId == requesterUserId
                && j.PartnerUserId == memberUserId && j.Status == JointBudgetStatus.Active, ct))
            return false;

        if (share.Role == newRole)
            return true; // No-op write; idempotent for repeated UI changes.

        share.Role = newRole;
        await db.SaveChangesAsync(ct);
        return true;
    }

    private async Task<IReadOnlyList<ActiveShareGrant>> GetActiveSharesAsync(
        string requesterUserId,
        CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);

        // Savings: any membership row on an account owned by the requester. Exclude the owner
        // themselves — they're implicit and would otherwise show as a self-share, which is noise
        // in the audit list. (Member rows never carry the owner here, but the join leaves the
        // possibility open if the schema ever changes; the explicit filter is cheap insurance.)
        var savingsRows = await (
            from m in db.SavingsAccountMembers
            join a in db.SavingsAccounts on m.SavingsAccountId equals a.Id
            join u in db.Users on m.UserId equals u.Id
            where a.UserId == requesterUserId && m.UserId != requesterUserId
            select new
            {
                ResourceId = a.Id,
                ResourceName = a.Name,
                MemberUserId = m.UserId,
                MemberEmail = u.Email,
                MemberDisplayName = u.DisplayName,
                GrantedAt = m.GrantedAt,
                Role = m.Role,
            }).ToListAsync(ct);

        // Budgets: one share row per (owner, member) pair — there is no resource id, the
        // grant covers the owner's whole budget module. ResourceId is set to 0 since the hub's
        // revoke path dispatches on ResourceType (budget revoke only needs the member id).
        var budgetRows = await (
            from s in db.BudgetShares
            join u in db.Users on s.MemberUserId equals u.Id
            where s.OwnerUserId == requesterUserId && s.MemberUserId != requesterUserId
            select new
            {
                MemberUserId = s.MemberUserId,
                MemberEmail = u.Email,
                MemberDisplayName = u.DisplayName,
                GrantedAt = s.GrantedAt,
                Role = s.Role,
            }).ToListAsync(ct);

        // Debts: same shape as savings — any membership row on a debt owned by the requester.
        var debtRows = await (
            from m in db.DebtMembers
            join d in db.Debts on m.DebtId equals d.Id
            join u in db.Users on m.UserId equals u.Id
            where d.UserId == requesterUserId && m.UserId != requesterUserId
            select new
            {
                ResourceId = d.Id,
                ResourceName = d.Name,
                MemberUserId = m.UserId,
                MemberEmail = u.Email,
                MemberDisplayName = u.DisplayName,
                GrantedAt = m.GrantedAt,
            }).ToListAsync(ct);

        var grants = new List<ActiveShareGrant>(savingsRows.Count + budgetRows.Count + debtRows.Count);
        // Savings now carries a Viewer/Editor distinction; the BudgetRole field stays at Editor
        // for backwards compatibility (callers that ignore SavingsRole still see "has access").
        grants.AddRange(savingsRows.Select(r => new ActiveShareGrant(
            ResourceType.SavingsAccount, r.ResourceId, r.ResourceName,
            r.MemberUserId, r.MemberEmail, r.GrantedAt, BudgetRole.Editor, r.MemberDisplayName,
            SavingsRole: r.Role)));
        grants.AddRange(budgetRows.Select(r => new ActiveShareGrant(
            ResourceType.Budget, 0, "All budgets",
            r.MemberUserId, r.MemberEmail, r.GrantedAt, r.Role, r.MemberDisplayName)));
        grants.AddRange(debtRows.Select(r => new ActiveShareGrant(
            ResourceType.Debt, r.ResourceId, r.ResourceName,
            r.MemberUserId, r.MemberEmail, r.GrantedAt, BudgetRole.Editor, r.MemberDisplayName)));
        return grants
            .OrderBy(g => g.ResourceType)
            .ThenBy(g => g.ResourceName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(g => g.MemberDisplay, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public async Task<IReadOnlyList<PendingInviteSummary>> GetPendingInvitesAsync(
        string requesterUserId,
        CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var now = clock.GetUtcNow();

        // The IsActive predicate runs in memory (SQLite can't translate the multi-nullable
        // comparisons); narrow by inviter first to keep the pass tight. Budget invitations are per
        // (inviter, invitee) with no resource, so they carry a fixed label.
        var budgetInvites = await db.BudgetInvitations
            .Where(i => i.InviterUserId == requesterUserId)
            .ToListAsync(ct);

        return budgetInvites
            .Where(i => i.IsActive(now))
            .Select(i => new PendingInviteSummary(
                ResourceType.Budget, 0, "All budgets",
                i.Id, i.InviteeEmail,
                i.CreatedAt, i.ExpiresAt))
            .OrderByDescending(p => p.CreatedAt)
            .ToList();
    }


    public async Task<IReadOnlyList<ShareableResource>> GetOwnedResourcesAsync(
        string requesterUserId,
        CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);

        var savings = await db.SavingsAccounts
            .Where(a => a.UserId == requesterUserId && !a.IsArchived)
            .OrderBy(a => a.Name)
            .Select(a => new ShareableResource(ResourceType.SavingsAccount, a.Id, a.Name))
            .ToListAsync(ct);

        var debts = await db.Debts
            .Where(d => d.UserId == requesterUserId && !d.IsArchived)
            .OrderBy(d => d.Name)
            .Select(d => new ShareableResource(ResourceType.Debt, d.Id, d.Name))
            .ToListAsync(ct);

        // The whole budget is shared by invitation, never granted per resource, so it is not listed.
        var result = new List<ShareableResource>(savings.Count + debts.Count);
        result.AddRange(savings);
        result.AddRange(debts);
        return result;
    }

    public async Task<IReadOnlyList<MemberSummary>> GetMembersAsync(
        string requesterUserId,
        CancellationToken ct = default)
    {
        // Reuse GetActiveSharesAsync and aggregate in memory. The hub grant counts are tiny
        // (one row per partner per resource), so an in-memory group-by is cheaper than another
        // pair of queries — and keeps the access-list policy in one place.
        var grants = await GetActiveSharesAsync(requesterUserId, ct);
        return grants
            .GroupBy(g => g.MemberUserId)
            .Select(grp =>
            {
                var budget = grp.FirstOrDefault(g => g.ResourceType == ResourceType.Budget);
                var savings = grp
                    .Where(g => g.ResourceType == ResourceType.SavingsAccount)
                    // SavingsRole is non-null on savings rows by construction (see GetActiveSharesAsync);
                    // fall back to Editor if a row ever slips through without it.
                    .Select(g => new SharedSavingsAccount(g.ResourceId, g.ResourceName,
                        g.SavingsRole ?? SavingsAccountRole.Editor))
                    .OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase)
                    .ToList();
                var debts = grp
                    .Where(g => g.ResourceType == ResourceType.Debt)
                    .Select(g => new SharedDebt(g.ResourceId, g.ResourceName))
                    .OrderBy(d => d.Name, StringComparer.OrdinalIgnoreCase)
                    .ToList();
                return new MemberSummary(
                    MemberUserId: grp.Key,
                    MemberEmail: grp.First().MemberEmail,
                    BudgetRole: budget is null ? null : budget.Role,
                    SharedSavingsAccounts: savings,
                    SharedDebts: debts,
                    MemberSince: grp.Min(g => g.GrantedAt),
                    MemberDisplayName: grp.First().MemberDisplayName);
            })
            .OrderBy(m => m.MemberDisplay, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public async Task<bool> UpdateSavingsShareRoleAsync(
        string requesterUserId,
        int savingsAccountId,
        string memberUserId,
        SavingsAccountRole newRole,
        CancellationToken ct = default)
    {
        // Same shape as UpdateBudgetShareRoleAsync: defensive clamp, owner-only check, idempotent
        // no-op when the row already carries the requested role.
        if (requesterUserId == memberUserId)
            return false;
        if (newRole is not (SavingsAccountRole.Viewer or SavingsAccountRole.Editor))
            return false;

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        // Owner check via the account, not the member row — a misconfigured row pointing at the
        // requester's account but owned by someone else still wouldn't let the requester demote.
        var account = await db.SavingsAccounts.FirstOrDefaultAsync(a => a.Id == savingsAccountId, ct);
        if (account is null || account.UserId != requesterUserId)
            return false;

        var membership = await db.SavingsAccountMembers
            .FirstOrDefaultAsync(m => m.SavingsAccountId == savingsAccountId && m.UserId == memberUserId, ct);
        if (membership is null)
            return false;

        if (membership.Role == newRole)
            return true;

        membership.Role = newRole;
        await db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<bool> RevokeMemberAsync(
        string requesterUserId,
        int savingsAccountId,
        string memberUserId,
        CancellationToken ct = default)
    {
        if (requesterUserId == memberUserId)
            return false;

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var account = await db.SavingsAccounts.FirstOrDefaultAsync(a => a.Id == savingsAccountId, ct);
        if (account is null || account.UserId != requesterUserId)
            return false;

        var membership = await db.SavingsAccountMembers
            .FirstOrDefaultAsync(m => m.SavingsAccountId == savingsAccountId && m.UserId == memberUserId, ct);
        if (membership is null)
            return false;

        db.SavingsAccountMembers.Remove(membership);
        await db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<GrantAccessStatus> GrantSavingsToPartnerAsync(
        string requesterUserId,
        int savingsAccountId,
        string memberUserId,
        SavingsAccountRole role = SavingsAccountRole.Editor,
        CancellationToken ct = default)
    {
        if (requesterUserId == memberUserId)
            return GrantAccessStatus.NotOwner;
        // Defensive clamp: the API surface is the enum, but a caller could still cast an
        // out-of-range value. Editor / Viewer are the only end-user roles; Owner is reserved
        // for the implicit owner and isn't a valid grant target.
        if (role is not (SavingsAccountRole.Viewer or SavingsAccountRole.Editor))
            role = SavingsAccountRole.Editor;

        await using var db = await dbFactory.CreateDbContextAsync(ct);

        var account = await db.SavingsAccounts.FirstOrDefaultAsync(a => a.Id == savingsAccountId, ct);
        if (account is null)
            return GrantAccessStatus.AccountNotFound;
        if (account.UserId != requesterUserId)
            return GrantAccessStatus.NotOwner;

        // Already a member on this account? Treat as a successful no-op so the UI can be
        // idempotent (e.g. double-click on "share").
        var existing = await db.SavingsAccountMembers
            .AnyAsync(m => m.SavingsAccountId == savingsAccountId && m.UserId == memberUserId, ct);
        if (existing)
            return GrantAccessStatus.AlreadyHasAccess;

        // The target must already be a confirmed partner of the owner — see PartnershipPolicy.
        // Anyone else has to go through the invitation flow; granting access without an audit
        // trail to a stranger would defeat the email confirmation.
        if (!await PartnershipPolicy.IsConfirmedPartnerAsync(db, requesterUserId, memberUserId, ct))
            return GrantAccessStatus.NotAPartner;

        db.SavingsAccountMembers.Add(new SavingsAccountMember
        {
            SavingsAccountId = savingsAccountId,
            UserId = memberUserId,
            Role = role,
            GrantedAt = clock.GetUtcNow(),
            GrantedViaInvitationId = null, // Direct grant; no invitation to point at.
        });
        await db.SaveChangesAsync(ct);

        logger.LogInformation(
            "User {Owner} directly granted savings account {AccountId} to existing partner {Member}",
            requesterUserId, savingsAccountId, memberUserId);

        return GrantAccessStatus.Granted;
    }

    public async Task<GrantAccessStatus> GrantDebtToPartnerAsync(
        string requesterUserId,
        int debtId,
        string memberUserId,
        CancellationToken ct = default)
    {
        if (requesterUserId == memberUserId)
            return GrantAccessStatus.NotOwner;

        await using var db = await dbFactory.CreateDbContextAsync(ct);

        var debt = await db.Debts.FirstOrDefaultAsync(d => d.Id == debtId, ct);
        if (debt is null)
            return GrantAccessStatus.AccountNotFound;
        if (debt.UserId != requesterUserId)
            return GrantAccessStatus.NotOwner;

        var existing = await db.DebtMembers
            .AnyAsync(m => m.DebtId == debtId && m.UserId == memberUserId, ct);
        if (existing)
            return GrantAccessStatus.AlreadyHasAccess;

        // Same partnership gate as savings — see PartnershipPolicy. Strangers must go through the
        // invitation flow.
        if (!await PartnershipPolicy.IsConfirmedPartnerAsync(db, requesterUserId, memberUserId, ct))
            return GrantAccessStatus.NotAPartner;

        db.DebtMembers.Add(new DebtMember
        {
            DebtId = debtId,
            UserId = memberUserId,
            Role = DebtRole.Editor,
            GrantedAt = clock.GetUtcNow(),
        });
        await db.SaveChangesAsync(ct);

        logger.LogInformation(
            "User {Owner} directly granted debt {DebtId} to existing partner {Member}",
            requesterUserId, debtId, memberUserId);

        return GrantAccessStatus.Granted;
    }

    public async Task<bool> RevokeDebtMemberAsync(
        string requesterUserId,
        int debtId,
        string memberUserId,
        CancellationToken ct = default)
    {
        if (requesterUserId == memberUserId)
            return false;

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var debt = await db.Debts.FirstOrDefaultAsync(d => d.Id == debtId, ct);
        if (debt is null || debt.UserId != requesterUserId)
            return false;

        var membership = await db.DebtMembers
            .FirstOrDefaultAsync(m => m.DebtId == debtId && m.UserId == memberUserId, ct);
        if (membership is null)
            return false;

        db.DebtMembers.Remove(membership);
        await db.SaveChangesAsync(ct);
        return true;
    }


    private static string? NormaliseEmail(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return null;
        var trimmed = raw.Trim();
        // The bare address: "Bob <bob@x.test>" is stored, matched and mailed as "bob@x.test".
        try { return new MailAddress(trimmed).Address.ToLowerInvariant(); }
        catch (FormatException) { return null; }
    }
}
