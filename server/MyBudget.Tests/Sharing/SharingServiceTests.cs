using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using MyBudget.Data;
using MyBudget.Features.Debts.Domain;
using MyBudget.Features.Savings.Domain;
using MyBudget.Features.Sharing.Domain;
using MyBudget.Features.Sharing.Dtos;
using MyBudget.Features.Sharing.Services;
using MyBudget.Tests.Infrastructure;

namespace MyBudget.Tests.Sharing;

/// <summary>
/// Budget invitations, family member roles and direct grants of a savings goal or debt. Runs the real
/// service against SQLite in memory with fakes for the user lookup and the mail sender.
/// </summary>
public sealed class SharingServiceTests(SqliteInMemoryFixture fx) : IClassFixture<SqliteInMemoryFixture>
{
    private static readonly DateTimeOffset Now = new(2026, 2, 10, 12, 0, 0, TimeSpan.Zero);
    private const string Url = "/accept?token={token}";

    private SharingService NewService(FakeUserLookup lookup, FakeEmailSender? mail = null, DateTimeOffset? now = null,
        Microsoft.Extensions.Logging.ILogger<SharingService>? logger = null) =>
        new(fx, lookup, mail ?? new FakeEmailSender(), logger ?? NullLogger<SharingService>.Instance,
            new FixedTimeProvider(now ?? Now));

    private sealed record Pair(string Owner, string OwnerEmail, string Member, string MemberEmail)
    {
        public FakeUserLookup Lookup => new((Owner, OwnerEmail), (Member, MemberEmail));
    }

    /// <summary>The fixture is shared across the class, so every test seeds fresh ids.</summary>
    private async Task<Pair> SeedPairAsync()
    {
        var owner = TestData.User($"owner-{Guid.NewGuid():N}");
        var member = TestData.User($"member-{Guid.NewGuid():N}");
        owner.Email = $"{owner.Id}@example.test";
        member.Email = $"{member.Id}@example.test";
        await using var db = fx.NewContext();
        db.Users.AddRange(owner, member);
        await db.SaveChangesAsync();
        return new Pair(owner.Id, owner.Email, member.Id, member.Email);
    }

    private async Task<Pair> SeedPartnersAsync(BudgetRole role = BudgetRole.Editor)
    {
        var p = await SeedPairAsync();
        await using var db = fx.NewContext();
        db.BudgetShares.Add(new BudgetShare { OwnerUserId = p.Owner, MemberUserId = p.Member, Role = role, GrantedAt = Now });
        await db.SaveChangesAsync();
        return p;
    }

    private async Task<int> SeedGoalAsync(string owner, bool archived = false, string name = "Vacation")
    {
        await using var db = fx.NewContext();
        var goal = new SavingsAccount { UserId = owner, Name = name, Currency = "CAD", CreatedAt = Now, IsArchived = archived };
        db.SavingsAccounts.Add(goal);
        await db.SaveChangesAsync();
        return goal.Id;
    }

    private async Task<int> SeedDebtAsync(string owner, string name = "Car loan")
    {
        await using var db = fx.NewContext();
        var debt = new Debt { UserId = owner, Name = name, OriginalPrincipalMinor = 100_000, CurrentBalanceMinor = 100_000, CreatedAt = Now };
        db.Debts.Add(debt);
        await db.SaveChangesAsync();
        return debt.Id;
    }

    private async Task<string> InviteAsync(SharingService svc, FakeEmailSender mail, Pair p, BudgetRole role = BudgetRole.Editor)
    {
        var res = await svc.CreateBudgetInvitationAsync(p.Owner, p.MemberEmail, role, Url);
        res.Status.Should().Be(CreateInvitationStatus.Sent);
        return FakeEmailSender.ExtractToken(mail.Sent[^1].Body);
    }

    // ----- Invitations: create -----

    [Fact]
    public async Task Create_then_accept_inserts_the_share_at_the_baked_role_and_marks_the_invitation_accepted()
    {
        var p = await SeedPairAsync();
        var mail = new FakeEmailSender();
        var svc = NewService(p.Lookup, mail);

        // Mixed case on purpose: the stored address is normalised.
        var create = await svc.CreateBudgetInvitationAsync(p.Owner, p.MemberEmail.ToUpperInvariant(), BudgetRole.Viewer, Url);
        create.Status.Should().Be(CreateInvitationStatus.Sent);
        mail.Sent.Should().ContainSingle().Which.To.Should().Be(p.MemberEmail.ToLowerInvariant());

        var accept = await svc.AcceptBudgetInvitationAsync(p.Member, FakeEmailSender.ExtractToken(mail.Sent[0].Body));
        accept.Status.Should().Be(AcceptInvitationStatus.Accepted);

        await using var db = fx.NewContext();
        var share = await db.BudgetShares.SingleAsync(s => s.OwnerUserId == p.Owner);
        share.MemberUserId.Should().Be(p.Member);
        share.Role.Should().Be(BudgetRole.Viewer);
        share.GrantedViaInvitationId.Should().Be(create.InvitationId);
        var invite = await db.BudgetInvitations.SingleAsync(i => i.Id == create.InvitationId);
        invite.AcceptedAt.Should().Be(Now);
        invite.AcceptedByUserId.Should().Be(p.Member);
    }

    [Fact]
    public async Task Token_hash_only_is_stored()
    {
        var p = await SeedPairAsync();
        var mail = new FakeEmailSender();
        var svc = NewService(p.Lookup, mail);
        var raw = await InviteAsync(svc, mail, p);

        await using var db = fx.NewContext();
        var invite = await db.BudgetInvitations.SingleAsync(i => i.InviterUserId == p.Owner);
        invite.TokenHash.Should().NotBe(raw).And.NotContain(raw);
        invite.TokenHash.Should().Be(InvitationTokens.Hash(raw));
        raw.Should().HaveLength(43, "256 bits as base64url");
    }

    [Fact]
    public async Task Invite_without_working_mail_is_EmailDeliveryFailed_saved_and_never_logs_the_token()
    {
        var p = await SeedPairAsync();
        var mail = new FakeEmailSender { Fail = true };
        var log = new CapturingLogger<SharingService>();
        var svc = NewService(p.Lookup, mail, logger: log);

        var res = await svc.CreateBudgetInvitationAsync(p.Owner, p.MemberEmail, BudgetRole.Editor, Url);

        res.Status.Should().Be(CreateInvitationStatus.EmailDeliveryFailed);
        res.InvitationId.Should().NotBeNull();
        await using var db = fx.NewContext();
        var invite = await db.BudgetInvitations.SingleAsync(i => i.Id == res.InvitationId);
        invite.IsActive(Now).Should().BeTrue("the owner can still cancel it, and it counts as pending");
        log.Lines.Should().NotBeEmpty();
        log.Lines.Should().NotContain(l => l.Contains("token=") || l.Contains(invite.TokenHash));
        log.Lines.Should().NotContain(l => l.Contains(p.MemberEmail, StringComparison.OrdinalIgnoreCase),
            "the invitee's address is personal data and is never logged");
    }

    [Fact]
    public async Task Invite_in_display_name_form_stores_and_sends_to_the_bare_address()
    {
        var p = await SeedPairAsync();
        var mail = new FakeEmailSender();

        var res = await NewService(p.Lookup, mail)
            .CreateBudgetInvitationAsync(p.Owner, $"Bob <{p.MemberEmail.ToUpperInvariant()}>", BudgetRole.Editor, Url);

        res.Status.Should().Be(CreateInvitationStatus.Sent);
        mail.Sent.Should().ContainSingle().Which.To.Should().Be(p.MemberEmail);
        await using var db = fx.NewContext();
        (await db.BudgetInvitations.SingleAsync(i => i.Id == res.InvitationId)).InviteeEmail.Should().Be(p.MemberEmail);
    }

    [Fact]
    public async Task Invite_self_in_display_name_form_is_CannotInviteSelf()
    {
        var p = await SeedPairAsync();
        var res = await NewService(p.Lookup).CreateBudgetInvitationAsync(p.Owner, $"Me <{p.OwnerEmail}>", BudgetRole.Editor, Url);
        res.Status.Should().Be(CreateInvitationStatus.CannotInviteSelf);
    }

    [Fact]
    public async Task Invite_self_is_CannotInviteSelf()
    {
        var p = await SeedPairAsync();
        var res = await NewService(p.Lookup).CreateBudgetInvitationAsync(p.Owner, p.OwnerEmail, BudgetRole.Editor, Url);
        res.Status.Should().Be(CreateInvitationStatus.CannotInviteSelf);
    }

    [Fact]
    public async Task Invite_unknown_email_is_Sent_so_the_person_can_register_then_accept()
    {
        // Pins the source: a budget invitation does not require an existing account (there is no
        // "account not found" outcome; that status only existed for savings invitations).
        var p = await SeedPairAsync();
        var mail = new FakeEmailSender();
        var res = await NewService(p.Lookup, mail).CreateBudgetInvitationAsync(p.Owner, "newcomer@example.test", BudgetRole.Editor, Url);
        res.Status.Should().Be(CreateInvitationStatus.Sent);
        mail.Sent.Should().ContainSingle().Which.To.Should().Be("newcomer@example.test");
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("not-an-email")]
    public async Task Invite_with_an_invalid_email_is_InvalidEmail(string email)
    {
        var p = await SeedPairAsync();
        var res = await NewService(p.Lookup).CreateBudgetInvitationAsync(p.Owner, email, BudgetRole.Editor, Url);
        res.Status.Should().Be(CreateInvitationStatus.InvalidEmail);
    }

    [Fact]
    public async Task Invite_of_an_existing_family_member_is_AlreadyMember()
    {
        var p = await SeedPartnersAsync();
        var res = await NewService(p.Lookup).CreateBudgetInvitationAsync(p.Owner, p.MemberEmail, BudgetRole.Editor, Url);
        res.Status.Should().Be(CreateInvitationStatus.AlreadyMember);
    }

    [Fact]
    public async Task A_second_active_invitation_to_the_same_email_is_AlreadyInvited()
    {
        var p = await SeedPairAsync();
        var svc = NewService(p.Lookup);
        (await svc.CreateBudgetInvitationAsync(p.Owner, p.MemberEmail, BudgetRole.Editor, Url)).Status.Should().Be(CreateInvitationStatus.Sent);
        (await svc.CreateBudgetInvitationAsync(p.Owner, p.MemberEmail, BudgetRole.Editor, Url)).Status.Should().Be(CreateInvitationStatus.AlreadyInvited);
    }

    [Fact]
    public async Task An_out_of_range_role_is_clamped_to_Editor()
    {
        var p = await SeedPairAsync();
        var mail = new FakeEmailSender();
        var svc = NewService(p.Lookup, mail);
        var res = await svc.CreateBudgetInvitationAsync(p.Owner, p.MemberEmail, BudgetRole.Owner, Url);
        await using var db = fx.NewContext();
        (await db.BudgetInvitations.SingleAsync(i => i.Id == res.InvitationId)).GrantedRole.Should().Be(BudgetRole.Editor);
    }

    // ----- Invitations: accept (one test per outcome) -----

    [Fact]
    public async Task Accept_expired_is_Expired()
    {
        var p = await SeedPairAsync();
        var mail = new FakeEmailSender();
        var raw = await InviteAsync(NewService(p.Lookup, mail), mail, p);

        var res = await NewService(p.Lookup, now: Now.AddDays(8)).AcceptBudgetInvitationAsync(p.Member, raw);

        res.Status.Should().Be(AcceptInvitationStatus.Expired);
        await using var db = fx.NewContext();
        (await db.BudgetShares.AnyAsync(s => s.OwnerUserId == p.Owner)).Should().BeFalse();
    }

    [Fact]
    public async Task Accept_revoked_is_Revoked_even_when_it_would_also_be_expired()
    {
        var p = await SeedPairAsync();
        var mail = new FakeEmailSender();
        var svc = NewService(p.Lookup, mail);
        var raw = await InviteAsync(svc, mail, p);
        await using (var db = fx.NewContext())
        {
            var id = (await db.BudgetInvitations.SingleAsync(i => i.InviterUserId == p.Owner)).Id;
            (await svc.RevokeBudgetInvitationAsync(p.Owner, id)).Should().BeTrue();
        }

        (await NewService(p.Lookup, now: Now.AddDays(8)).AcceptBudgetInvitationAsync(p.Member, raw))
            .Status.Should().Be(AcceptInvitationStatus.Revoked);
    }

    [Fact]
    public async Task Accept_reused_is_AlreadyAccepted_and_adds_no_second_share()
    {
        var p = await SeedPairAsync();
        var mail = new FakeEmailSender();
        var svc = NewService(p.Lookup, mail);
        var raw = await InviteAsync(svc, mail, p);

        (await svc.AcceptBudgetInvitationAsync(p.Member, raw)).Status.Should().Be(AcceptInvitationStatus.Accepted);
        (await svc.AcceptBudgetInvitationAsync(p.Member, raw)).Status.Should().Be(AcceptInvitationStatus.AlreadyAccepted);

        await using var db = fx.NewContext();
        (await db.BudgetShares.CountAsync(s => s.OwnerUserId == p.Owner)).Should().Be(1);
    }

    [Fact]
    public async Task Accept_signed_in_as_someone_else_is_EmailMismatch()
    {
        var p = await SeedPairAsync();
        var other = TestData.User($"other-{Guid.NewGuid():N}");
        other.Email = $"{other.Id}@example.test";
        await using (var db = fx.NewContext()) { db.Users.Add(other); await db.SaveChangesAsync(); }
        var lookup = new FakeUserLookup((p.Owner, p.OwnerEmail), (p.Member, p.MemberEmail), (other.Id, other.Email));
        var mail = new FakeEmailSender();
        var raw = await InviteAsync(NewService(lookup, mail), mail, p);

        (await NewService(lookup).AcceptBudgetInvitationAsync(other.Id, raw)).Status.Should().Be(AcceptInvitationStatus.EmailMismatch);

        await using var check = fx.NewContext();
        (await check.BudgetShares.AnyAsync(s => s.OwnerUserId == p.Owner)).Should().BeFalse();
    }

    [Fact]
    public async Task Accept_matches_the_invited_email_case_insensitively()
    {
        var p = await SeedPairAsync();
        var mail = new FakeEmailSender();
        var raw = await InviteAsync(NewService(p.Lookup, mail), mail, p);
        // The account's stored email differs only by case from the (lower-cased) invited address.
        var shouty = new FakeUserLookup((p.Owner, p.OwnerEmail), (p.Member, p.MemberEmail.ToUpperInvariant()));

        (await NewService(shouty).AcceptBudgetInvitationAsync(p.Member, raw)).Status.Should().Be(AcceptInvitationStatus.Accepted);
    }

    [Theory]
    [InlineData("")]
    [InlineData("totally-not-a-token")]
    [InlineData("%%%")]
    public async Task Accept_with_a_bad_token_is_InvalidToken(string token)
    {
        var p = await SeedPairAsync();
        (await NewService(p.Lookup).AcceptBudgetInvitationAsync(p.Member, token)).Status.Should().Be(AcceptInvitationStatus.InvalidToken);
    }

    [Fact]
    public async Task The_inviter_accepting_their_own_invitation_is_AlreadyMember_and_adds_no_share()
    {
        var p = await SeedPairAsync();
        var mail = new FakeEmailSender();
        // Invite an address that resolves to the owner's own account under another case, bypassing the self check.
        var svc = NewService(p.Lookup, mail);
        var raw = await InviteAsync(svc, mail, p);
        await using (var db = fx.NewContext())
        {
            var inv = await db.BudgetInvitations.SingleAsync(i => i.InviterUserId == p.Owner);
            inv.InviteeEmail = p.OwnerEmail;
            await db.SaveChangesAsync();
        }

        (await svc.AcceptBudgetInvitationAsync(p.Owner, raw)).Status.Should().Be(AcceptInvitationStatus.AlreadyMember);
        await using var check = fx.NewContext();
        (await check.BudgetShares.AnyAsync(s => s.OwnerUserId == p.Owner)).Should().BeFalse();
    }

    // ----- Revoke and role -----

    [Fact]
    public async Task Only_the_inviter_can_cancel_a_pending_invitation_and_an_accepted_one_cannot_be_cancelled()
    {
        var p = await SeedPairAsync();
        var mail = new FakeEmailSender();
        var svc = NewService(p.Lookup, mail);
        var raw = await InviteAsync(svc, mail, p);
        Guid id;
        await using (var db = fx.NewContext())
            id = (await db.BudgetInvitations.SingleAsync(i => i.InviterUserId == p.Owner)).Id;

        (await svc.RevokeBudgetInvitationAsync(p.Member, id)).Should().BeFalse("a non-inviter cannot cancel");
        (await svc.AcceptBudgetInvitationAsync(p.Member, raw)).Status.Should().Be(AcceptInvitationStatus.Accepted);
        (await svc.RevokeBudgetInvitationAsync(p.Owner, id)).Should().BeFalse("an accepted invitation is revoked via the member instead");
    }

    [Fact]
    public async Task Revoking_the_member_removes_the_share_and_only_the_owner_may()
    {
        var p = await SeedPartnersAsync();
        var svc = NewService(p.Lookup);

        (await svc.RevokeBudgetMemberAsync(p.Member, p.Owner)).Should().BeFalse("the member holds no share on themselves");
        (await svc.RevokeBudgetMemberAsync(p.Owner, p.Owner)).Should().BeFalse("the owner cannot remove themselves");
        await using (var db = fx.NewContext())
            (await db.BudgetShares.AnyAsync(s => s.OwnerUserId == p.Owner)).Should().BeTrue();

        (await svc.RevokeBudgetMemberAsync(p.Owner, p.Member)).Should().BeTrue();
        await using var after = fx.NewContext();
        (await after.BudgetShares.AnyAsync(s => s.OwnerUserId == p.Owner)).Should().BeFalse();
    }

    [Fact]
    public async Task Budget_role_changes_in_place_for_the_owner_only_and_rejects_Owner()
    {
        var p = await SeedPartnersAsync(BudgetRole.Editor);
        var svc = NewService(p.Lookup);

        (await svc.UpdateBudgetShareRoleAsync(p.Member, p.Owner, BudgetRole.Viewer)).Should().BeFalse("a non-owner changes nothing");
        (await svc.UpdateBudgetShareRoleAsync(p.Owner, p.Member, BudgetRole.Owner)).Should().BeFalse("Owner is not a grantable role");
        await using (var db = fx.NewContext())
            (await db.BudgetShares.SingleAsync(s => s.OwnerUserId == p.Owner)).Role.Should().Be(BudgetRole.Editor);

        (await svc.UpdateBudgetShareRoleAsync(p.Owner, p.Member, BudgetRole.Viewer)).Should().BeTrue();
        (await svc.UpdateBudgetShareRoleAsync(p.Owner, p.Member, BudgetRole.Viewer)).Should().BeTrue("idempotent");
        await using var after = fx.NewContext();
        (await after.BudgetShares.SingleAsync(s => s.OwnerUserId == p.Owner)).Role.Should().Be(BudgetRole.Viewer);
    }

    [Fact]
    public async Task The_joint_budget_partner_cannot_be_demoted_to_Viewer_while_the_joint_budget_is_Active()
    {
        var p = await SeedPartnersAsync(BudgetRole.Editor);
        await using (var db = fx.NewContext())
        {
            db.JointBudgets.Add(new JointBudget
            {
                LedgerUserId = p.Owner, PartnerUserId = p.Member, ProposedByUserId = p.Owner,
                Status = JointBudgetStatus.Active, CreatedAt = Now, AcceptedAt = Now,
            });
            await db.SaveChangesAsync();
        }

        (await NewService(p.Lookup).UpdateBudgetShareRoleAsync(p.Owner, p.Member, BudgetRole.Viewer)).Should().BeFalse();
        await using var check = fx.NewContext();
        (await check.BudgetShares.SingleAsync(s => s.OwnerUserId == p.Owner)).Role.Should().Be(BudgetRole.Editor);
    }

    // ----- Direct grants of a savings goal or debt -----

    [Fact]
    public async Task Direct_grant_to_non_partner_is_NotAPartner()
    {
        var p = await SeedPairAsync();
        var goal = await SeedGoalAsync(p.Owner);
        var debt = await SeedDebtAsync(p.Owner);
        var svc = NewService(p.Lookup);

        (await svc.GrantSavingsToPartnerAsync(p.Owner, goal, p.Member)).Should().Be(GrantAccessStatus.NotAPartner);
        (await svc.GrantDebtToPartnerAsync(p.Owner, debt, p.Member)).Should().Be(GrantAccessStatus.NotAPartner);

        await using var db = fx.NewContext();
        (await db.SavingsAccountMembers.AnyAsync(m => m.UserId == p.Member)).Should().BeFalse();
        (await db.DebtMembers.AnyAsync(m => m.UserId == p.Member)).Should().BeFalse();
    }

    [Fact]
    public async Task A_family_member_can_be_granted_a_savings_goal_at_a_clamped_role_and_the_grant_is_idempotent()
    {
        var p = await SeedPartnersAsync();
        var goal = await SeedGoalAsync(p.Owner);
        var svc = NewService(p.Lookup);

        (await svc.GrantSavingsToPartnerAsync(p.Owner, goal, p.Member, SavingsAccountRole.Owner)).Should().Be(GrantAccessStatus.Granted);
        (await svc.GrantSavingsToPartnerAsync(p.Owner, goal, p.Member)).Should().Be(GrantAccessStatus.AlreadyHasAccess);

        await using var db = fx.NewContext();
        var row = await db.SavingsAccountMembers.SingleAsync(m => m.SavingsAccountId == goal);
        row.Role.Should().Be(SavingsAccountRole.Editor, "Owner is not a grantable role");
        row.GrantedViaInvitationId.Should().BeNull();
    }

    [Fact]
    public async Task A_goal_member_counts_as_a_partner_for_a_debt_grant()
    {
        var p = await SeedPairAsync();
        var goal = await SeedGoalAsync(p.Owner);
        var debt = await SeedDebtAsync(p.Owner);
        await using (var db = fx.NewContext())
        {
            db.SavingsAccountMembers.Add(new SavingsAccountMember { SavingsAccountId = goal, UserId = p.Member, Role = SavingsAccountRole.Viewer, GrantedAt = Now });
            await db.SaveChangesAsync();
        }

        (await NewService(p.Lookup).GrantDebtToPartnerAsync(p.Owner, debt, p.Member)).Should().Be(GrantAccessStatus.Granted);
        await using var check = fx.NewContext();
        (await check.DebtMembers.SingleAsync(m => m.DebtId == debt)).Role.Should().Be(DebtRole.Editor);
    }

    [Fact]
    public async Task Granting_a_goal_or_debt_you_do_not_own_is_NotOwner_and_a_missing_one_is_AccountNotFound()
    {
        var p = await SeedPartnersAsync();
        var theirs = await SeedGoalAsync(p.Member, name: "Theirs");
        var theirDebt = await SeedDebtAsync(p.Member);
        var svc = NewService(p.Lookup);

        // The owner of the budget share tries to hand out a goal that belongs to the member.
        (await svc.GrantSavingsToPartnerAsync(p.Owner, theirs, p.Member)).Should().Be(GrantAccessStatus.NotOwner);
        (await svc.GrantDebtToPartnerAsync(p.Owner, theirDebt, p.Member)).Should().Be(GrantAccessStatus.NotOwner);
        (await svc.GrantSavingsToPartnerAsync(p.Owner, int.MaxValue, p.Member)).Should().Be(GrantAccessStatus.AccountNotFound);
        (await svc.GrantDebtToPartnerAsync(p.Owner, int.MaxValue, p.Member)).Should().Be(GrantAccessStatus.AccountNotFound);
        (await svc.GrantSavingsToPartnerAsync(p.Owner, theirs, p.Owner)).Should().Be(GrantAccessStatus.NotOwner, "self-grant");

        await using var db = fx.NewContext();
        (await db.SavingsAccountMembers.AnyAsync(m => m.SavingsAccountId == theirs)).Should().BeFalse();
        (await db.DebtMembers.AnyAsync(m => m.DebtId == theirDebt)).Should().BeFalse();
    }

    [Fact]
    public async Task A_non_owner_cannot_change_or_revoke_someone_elses_goal_or_debt_member()
    {
        var p = await SeedPartnersAsync();
        var goal = await SeedGoalAsync(p.Owner);
        var debt = await SeedDebtAsync(p.Owner);
        var svc = NewService(p.Lookup);
        await svc.GrantSavingsToPartnerAsync(p.Owner, goal, p.Member, SavingsAccountRole.Editor);
        await svc.GrantDebtToPartnerAsync(p.Owner, debt, p.Member);

        // The member attacks their own access and the owner's.
        (await svc.UpdateSavingsShareRoleAsync(p.Member, goal, p.Member, SavingsAccountRole.Viewer)).Should().BeFalse();
        (await svc.RevokeMemberAsync(p.Member, goal, p.Member)).Should().BeFalse();
        (await svc.RevokeDebtMemberAsync(p.Member, debt, p.Member)).Should().BeFalse();

        await using var db = fx.NewContext();
        (await db.SavingsAccountMembers.SingleAsync(m => m.SavingsAccountId == goal)).Role.Should().Be(SavingsAccountRole.Editor);
        (await db.DebtMembers.CountAsync(m => m.DebtId == debt)).Should().Be(1);
    }

    [Fact]
    public async Task The_owner_changes_and_revokes_goal_and_debt_members()
    {
        var p = await SeedPartnersAsync();
        var goal = await SeedGoalAsync(p.Owner);
        var debt = await SeedDebtAsync(p.Owner);
        var svc = NewService(p.Lookup);
        await svc.GrantSavingsToPartnerAsync(p.Owner, goal, p.Member);
        await svc.GrantDebtToPartnerAsync(p.Owner, debt, p.Member);

        (await svc.UpdateSavingsShareRoleAsync(p.Owner, goal, p.Member, SavingsAccountRole.Owner)).Should().BeFalse();
        (await svc.UpdateSavingsShareRoleAsync(p.Owner, goal, p.Member, SavingsAccountRole.Viewer)).Should().BeTrue();
        await using (var db = fx.NewContext())
            (await db.SavingsAccountMembers.SingleAsync(m => m.SavingsAccountId == goal)).Role.Should().Be(SavingsAccountRole.Viewer);

        (await svc.RevokeMemberAsync(p.Owner, goal, p.Member)).Should().BeTrue();
        (await svc.RevokeDebtMemberAsync(p.Owner, debt, p.Member)).Should().BeTrue();
        (await svc.RevokeMemberAsync(p.Owner, goal, p.Member)).Should().BeFalse("already gone");
        await using var after = fx.NewContext();
        (await after.SavingsAccountMembers.AnyAsync(m => m.SavingsAccountId == goal)).Should().BeFalse();
        (await after.DebtMembers.AnyAsync(m => m.DebtId == debt)).Should().BeFalse();
    }

    // ----- Hub reads -----

    [Fact]
    public async Task Members_aggregate_budget_role_goals_and_debts_per_family_member()
    {
        var p = await SeedPartnersAsync(BudgetRole.Viewer);
        var goal = await SeedGoalAsync(p.Owner, name: "Trip");
        var debt = await SeedDebtAsync(p.Owner, name: "Loan");
        var svc = NewService(p.Lookup);
        await svc.GrantSavingsToPartnerAsync(p.Owner, goal, p.Member, SavingsAccountRole.Viewer);
        await svc.GrantDebtToPartnerAsync(p.Owner, debt, p.Member);

        var members = await svc.GetMembersAsync(p.Owner);

        var m = members.Should().ContainSingle().Subject;
        m.MemberUserId.Should().Be(p.Member);
        m.BudgetRole.Should().Be(BudgetRole.Viewer);
        m.SharedSavingsAccounts.Should().ContainSingle().Which.Should().Be(new SharedSavingsAccount(goal, "Trip", SavingsAccountRole.Viewer));
        m.SharedDebts.Should().ContainSingle().Which.Should().Be(new SharedDebt(debt, "Loan"));
        (await svc.GetMembersAsync(p.Member)).Should().BeEmpty("the member has shared nothing out");
    }

    [Fact]
    public async Task Pending_lists_only_the_requesters_active_budget_invitations()
    {
        var p = await SeedPairAsync();
        var mail = new FakeEmailSender();
        var svc = NewService(p.Lookup, mail);
        await InviteAsync(svc, mail, p);

        var mine = await svc.GetPendingInvitesAsync(p.Owner);
        mine.Should().ContainSingle().Which.Should().Match<PendingInviteSummary>(
            s => s.ResourceType == ResourceType.Budget && s.InviteeEmail == p.MemberEmail && s.ExpiresAt == Now.AddDays(7));
        (await svc.GetPendingInvitesAsync(p.Member)).Should().BeEmpty();
        (await NewService(p.Lookup, now: Now.AddDays(8)).GetPendingInvitesAsync(p.Owner)).Should().BeEmpty("expired");
    }

    [Fact]
    public async Task Owned_resources_are_the_requesters_unarchived_goals_and_debts()
    {
        var p = await SeedPairAsync();
        var goal = await SeedGoalAsync(p.Owner, name: "Open");
        await SeedGoalAsync(p.Owner, archived: true, name: "Done");
        await SeedGoalAsync(p.Member, name: "Not mine");
        var debt = await SeedDebtAsync(p.Owner);

        var owned = await NewService(p.Lookup).GetOwnedResourcesAsync(p.Owner);

        owned.Should().BeEquivalentTo([
            new ShareableResource(ResourceType.SavingsAccount, goal, "Open"),
            new ShareableResource(ResourceType.Debt, debt, "Car loan")]);
    }
}
