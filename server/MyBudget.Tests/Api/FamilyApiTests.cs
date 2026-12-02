using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MyBudget.Data;
using MyBudget.Features.Debts.Domain;
using MyBudget.Features.Savings.Domain;
using MyBudget.Features.Sharing.Domain;
using MyBudget.Features.Sharing.Dtos;
using MyBudget.Features.Sharing.Services;
using MyBudget.Tests.Infrastructure;

namespace MyBudget.Tests.Api;

/// <summary>
/// The /api/family hub: who may invite, change roles, grant and revoke over HTTP. Mail goes to a recording
/// fake (SMTP is never contacted); one test uses the app's real no-SMTP sender.
/// </summary>
[Collection(ApiHostCollection.Name)]
public sealed class FamilyApiTests : IDisposable
{
    private static readonly FakeEmailSender Mail = new();
    private readonly ApiTestHost _host = new(createSchema: true,
        configureServices: s => s.AddSingleton<IAppEmailSender>(Mail));
    private readonly ApiTestHost _noSmtp = new(createSchema: true);

    public void Dispose() { _host.Dispose(); _noSmtp.Dispose(); }

    private static async Task<HttpClient> ClientAsync(ApiTestHost host, string userId)
    {
        var client = await host.CreateClientAsync(userId);
        client.DefaultRequestHeaders.Add("X-CSRF-TOKEN", await host.GetCsrfTokenAsync(client));
        return client;
    }

    private static async Task<string> SeedUserAsync(ApiTestHost host, string id, string? displayName = null)
    {
        await host.SeedAsync(db =>
        {
            var u = TestData.User(id);
            u.Email = $"{id}@example.test"; u.NormalizedEmail = u.Email.ToUpperInvariant(); u.DisplayName = displayName;
            db.Users.Add(u);
            return Task.CompletedTask;
        });
        return id;
    }

    private async Task<AppDbContext> DbAsync() =>
        await _host.Services.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync();

    /// <summary>Owner "o" and a family member "m" holding a share at <paramref name="role"/>, plus a goal and a debt of o's.</summary>
    private async Task<(string O, string M, int Goal, int Debt)> SeedPartnersAsync(string prefix, BudgetRole role = BudgetRole.Editor)
    {
        var (o, m) = ($"{prefix}-o", $"{prefix}-m");
        await SeedUserAsync(_host, o, "Owen");
        await SeedUserAsync(_host, m, "Mia");
        SavingsAccount goal = null!; Debt debt = null!;
        await _host.SeedAsync(db =>
        {
            db.BudgetShares.Add(new BudgetShare { OwnerUserId = o, MemberUserId = m, Role = role, GrantedAt = DateTimeOffset.UnixEpoch });
            goal = new SavingsAccount { UserId = o, Name = "Trip", Currency = "CAD", CreatedAt = DateTimeOffset.UnixEpoch };
            debt = new Debt { UserId = o, Name = "Loan", OriginalPrincipalMinor = 1000, CurrentBalanceMinor = 1000 };
            db.SavingsAccounts.Add(goal); db.Debts.Add(debt);
            return Task.CompletedTask;
        });
        return (o, m, goal.Id, debt.Id);
    }

    private static async Task<JsonElement> JsonAsync(HttpResponseMessage res)
    {
        res.StatusCode.Should().Be(HttpStatusCode.OK, await res.Content.ReadAsStringAsync());
        return await res.Content.ReadFromJsonAsync<JsonElement>();
    }

    // ----- Auth and CSRF -----

    [Fact]
    public async Task Family_requires_sign_in_and_every_write_requires_a_csrf_token()
    {
        var anon = await _host.CreateClientAsync(null);
        (await anon.GetAsync("/api/family")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        var noToken = await _host.CreateClientAsync("fam-csrf");
        foreach (var path in new[] { "invite", "budget-role", "budget-revoke", "savings-grant", "savings-role",
                     "savings-revoke", "debt-grant", "debt-revoke", "invite-cancel" })
        {
            var res = await noToken.PostAsJsonAsync($"/api/family/{path}", new { });
            res.StatusCode.Should().Be(HttpStatusCode.BadRequest, path);
            (await res.Content.ReadAsStringAsync()).Should().Contain("Invalid or missing antiforgery token.", path);
        }
    }

    // ----- GET /family -----

    [Fact]
    public async Task Hub_lists_members_with_grants_pending_invites_and_owned_resources_with_no_joint_yet()
    {
        var (o, m, goal, debt) = await SeedPartnersAsync("hub", BudgetRole.Viewer);
        await _host.SeedAsync(db =>
        {
            db.SavingsAccountMembers.Add(new SavingsAccountMember { SavingsAccountId = goal, UserId = m, Role = SavingsAccountRole.Viewer, GrantedAt = DateTimeOffset.UnixEpoch });
            db.DebtMembers.Add(new DebtMember { DebtId = debt, UserId = m, Role = DebtRole.Editor, GrantedAt = DateTimeOffset.UnixEpoch });
            return Task.CompletedTask;
        });
        var c = await ClientAsync(_host, o);

        var body = await JsonAsync(await c.GetAsync("/api/family"));

        var member = body.GetProperty("members").EnumerateArray().Should().ContainSingle().Subject;
        member.GetProperty("memberUserId").GetString().Should().Be(m);
        member.GetProperty("memberDisplay").GetString().Should().Be("Mia");
        member.GetProperty("budgetRole").GetString().Should().Be("Viewer");
        member.GetProperty("sharedSavings")[0].GetProperty("role").GetString().Should().Be("Viewer");
        member.GetProperty("sharedSavings")[0].GetProperty("savingsAccountId").GetInt32().Should().Be(goal);
        member.GetProperty("sharedDebts")[0].GetProperty("name").GetString().Should().Be("Loan");
        body.GetProperty("ownedSavings")[0].GetProperty("name").GetString().Should().Be("Trip");
        body.GetProperty("ownedDebts")[0].GetProperty("resourceId").GetInt32().Should().Be(debt);
        body.GetProperty("pending").GetArrayLength().Should().Be(0);
        body.GetProperty("joint").ValueKind.Should().Be(JsonValueKind.Null);
        // A confirmed family member is a joint-budget candidate; only their display name is exposed.
        var candidate = body.GetProperty("jointCandidates").EnumerateArray().Should().ContainSingle().Subject;
        candidate.GetProperty("userId").GetString().Should().Be(m);
        candidate.GetProperty("name").GetString().Should().Be("Mia");
        body.GetRawText().Should().NotContain("@", "the hub never exposes a family member's email");

        // The partner's own hub shows nobody (they have shared nothing out).
        (await JsonAsync(await (await ClientAsync(_host, m)).GetAsync("/api/family"))).GetProperty("members").GetArrayLength().Should().Be(0);
    }

    // ----- invite -----

    [Fact]
    public async Task Invite_sends_mail_with_the_accept_link_and_lists_as_pending_with_ResourceType_as_a_string()
    {
        var o = await SeedUserAsync(_host, "inv-o", "Owen");
        var c = await ClientAsync(_host, o);
        var before = Mail.Sent.Count;

        var res = await c.PostAsJsonAsync("/api/family/invite", new { email = "  Guest@Example.Test " });

        (await JsonAsync(res)).GetProperty("status").GetString().Should().Be("Sent");
        var sent = Mail.Sent.Skip(before).Should().ContainSingle(x => x.To == "guest@example.test").Subject;
        sent.Body.Should().Contain("http://localhost/Account/Invitations/Accept?token=");
        sent.Body.Should().Contain("My Budget");
        var pending = (await JsonAsync(await c.GetAsync("/api/family"))).GetProperty("pending").EnumerateArray().Should().ContainSingle().Subject;
        pending.GetProperty("resourceType").GetString().Should().Be("Budget", "enums serialize as names, not numbers");
        pending.GetProperty("inviteeEmail").GetString().Should().Be("guest@example.test");
    }

    [Fact]
    public async Task Invite_without_smtp_configured_is_EmailDeliveryFailed_and_the_invitation_is_saved()
    {
        var o = await SeedUserAsync(_noSmtp, "nosmtp-o");
        var c = await ClientAsync(_noSmtp, o);

        var res = await c.PostAsJsonAsync("/api/family/invite", new { email = "guest@example.test" });

        (await JsonAsync(res)).GetProperty("status").GetString().Should().Be("EmailDeliveryFailed");
        var family = await JsonAsync(await c.GetAsync("/api/family"));
        family.GetProperty("pending").GetArrayLength().Should().Be(1, "the saved invitation can still be cancelled");
    }

    [Fact]
    public async Task Invite_statuses_for_self_blank_and_duplicate()
    {
        var o = await SeedUserAsync(_host, "invs-o");
        var c = await ClientAsync(_host, o);

        (await c.PostAsJsonAsync("/api/family/invite", new { email = " " })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await JsonAsync(await c.PostAsJsonAsync("/api/family/invite", new { email = "invs-o@example.test" }))).GetProperty("status").GetString().Should().Be("CannotInviteSelf");
        (await JsonAsync(await c.PostAsJsonAsync("/api/family/invite", new { email = "nope" }))).GetProperty("status").GetString().Should().Be("InvalidEmail");
        (await JsonAsync(await c.PostAsJsonAsync("/api/family/invite", new { email = "x@example.test" }))).GetProperty("status").GetString().Should().Be("Sent");
        (await JsonAsync(await c.PostAsJsonAsync("/api/family/invite", new { email = "x@example.test" }))).GetProperty("status").GetString().Should().Be("AlreadyInvited");
    }

    [Fact]
    public async Task Invite_cancel_revokes_a_pending_budget_invitation_but_not_for_another_user_or_another_resource_type()
    {
        var o = await SeedUserAsync(_host, "can-o");
        var other = await SeedUserAsync(_host, "can-x");
        var c = await ClientAsync(_host, o);
        await c.PostAsJsonAsync("/api/family/invite", new { email = "g@example.test" });
        var id = (await JsonAsync(await c.GetAsync("/api/family"))).GetProperty("pending")[0].GetProperty("invitationId").GetGuid();

        (await (await ClientAsync(_host, other)).PostAsJsonAsync("/api/family/invite-cancel",
            new { invitationId = id, resourceType = "Budget" })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await c.PostAsJsonAsync("/api/family/invite-cancel", new { invitationId = id, resourceType = "SavingsAccount" }))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden, "savings goals have no email invitations");
        (await c.PostAsJsonAsync("/api/family/invite-cancel", new { invitationId = id, resourceType = "Debt" }))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
        await using (var db = await DbAsync())
            (await db.BudgetInvitations.SingleAsync(i => i.Id == id)).RevokedAt.Should().BeNull("nothing changed");

        (await c.PostAsJsonAsync("/api/family/invite-cancel", new { invitationId = id, resourceType = "Budget" }))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await JsonAsync(await c.GetAsync("/api/family"))).GetProperty("pending").GetArrayLength().Should().Be(0);
    }

    [Fact]
    public async Task Concurrent_accept_creates_one_share()
    {
        var owner = await SeedUserAsync(_host, "race-o");
        var guest = await SeedUserAsync(_host, "race-g");
        var c = await ClientAsync(_host, owner);
        var before = Mail.Sent.Count;
        await c.PostAsJsonAsync("/api/family/invite", new { email = "race-g@example.test" });
        var token = FakeEmailSender.ExtractToken(Mail.Sent[before].Body);

        var results = await Task.WhenAll(Enumerable.Range(0, 4).Select(async _ =>
        {
            using var scope = _host.Services.CreateScope();
            return (await scope.ServiceProvider.GetRequiredService<ISharingService>().AcceptBudgetInvitationAsync(guest, token)).Status;
        }));

        results.Should().Contain(AcceptInvitationStatus.Accepted);
        results.Should().OnlyContain(s => s == AcceptInvitationStatus.Accepted || s == AcceptInvitationStatus.AlreadyAccepted || s == AcceptInvitationStatus.AlreadyMember);
        await using var db = await DbAsync();
        (await db.BudgetShares.CountAsync(s => s.OwnerUserId == owner && s.MemberUserId == guest)).Should().Be(1);
    }

    // ----- budget role and revoke -----

    [Fact]
    public async Task Budget_role_and_revoke_work_for_the_owner_and_are_403_for_anyone_else_changing_nothing()
    {
        var (o, m, _, _) = await SeedPartnersAsync("br");
        var stranger = await SeedUserAsync(_host, "br-x");
        var owner = await ClientAsync(_host, o);

        foreach (var who in new[] { m, stranger })
        {
            var c = await ClientAsync(_host, who);
            (await c.PostAsJsonAsync("/api/family/budget-role", new { memberUserId = m, role = "Viewer" })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
            (await c.PostAsJsonAsync("/api/family/budget-revoke", new { memberUserId = m })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        }
        await using (var db = await DbAsync())
            (await db.BudgetShares.SingleAsync(s => s.OwnerUserId == o)).Role.Should().Be(BudgetRole.Editor);

        (await owner.PostAsJsonAsync("/api/family/budget-role", new { memberUserId = m, role = "Viewer" })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        await using (var db = await DbAsync())
            (await db.BudgetShares.SingleAsync(s => s.OwnerUserId == o)).Role.Should().Be(BudgetRole.Viewer);
        (await owner.PostAsJsonAsync("/api/family/budget-revoke", new { memberUserId = m })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        await using var after = await DbAsync();
        (await after.BudgetShares.AnyAsync(s => s.OwnerUserId == o)).Should().BeFalse();
    }

    // ----- goal and debt grants -----

    [Fact]
    public async Task Goal_and_debt_grants_need_a_family_member_and_report_the_status_name()
    {
        var (o, m, goal, debt) = await SeedPartnersAsync("gr");
        var stranger = await SeedUserAsync(_host, "gr-x");
        var c = await ClientAsync(_host, o);

        (await JsonAsync(await c.PostAsJsonAsync("/api/family/savings-grant", new { savingsAccountId = goal, memberUserId = stranger, role = "Editor" })))
            .GetProperty("status").GetString().Should().Be("NotAPartner");
        (await JsonAsync(await c.PostAsJsonAsync("/api/family/debt-grant", new { debtId = debt, memberUserId = stranger })))
            .GetProperty("status").GetString().Should().Be("NotAPartner");
        (await JsonAsync(await c.PostAsJsonAsync("/api/family/savings-grant", new { savingsAccountId = goal, memberUserId = m, role = "Viewer" })))
            .GetProperty("status").GetString().Should().Be("Granted");
        (await JsonAsync(await c.PostAsJsonAsync("/api/family/savings-grant", new { savingsAccountId = goal, memberUserId = m, role = "Viewer" })))
            .GetProperty("status").GetString().Should().Be("AlreadyHasAccess");
        (await JsonAsync(await c.PostAsJsonAsync("/api/family/debt-grant", new { debtId = debt, memberUserId = m })))
            .GetProperty("status").GetString().Should().Be("Granted");

        await using var db = await DbAsync();
        (await db.SavingsAccountMembers.SingleAsync(x => x.SavingsAccountId == goal)).Role.Should().Be(SavingsAccountRole.Viewer);
        (await db.DebtMembers.CountAsync(x => x.DebtId == debt)).Should().Be(1);
    }

    [Fact]
    public async Task A_non_owner_granting_changing_or_revoking_someone_elses_goal_or_debt_is_refused_and_nothing_changes()
    {
        var (o, m, goal, debt) = await SeedPartnersAsync("na");
        var owner = await ClientAsync(_host, o);
        await owner.PostAsJsonAsync("/api/family/savings-grant", new { savingsAccountId = goal, memberUserId = m, role = "Editor" });
        await owner.PostAsJsonAsync("/api/family/debt-grant", new { debtId = debt, memberUserId = m });
        var intruder = await SeedUserAsync(_host, "na-x");
        // The intruder is a confirmed partner of the member, so the partnership gate alone would not stop them.
        await _host.SeedAsync(db => { db.BudgetShares.Add(new BudgetShare { OwnerUserId = m, MemberUserId = intruder, Role = BudgetRole.Editor, GrantedAt = DateTimeOffset.UnixEpoch }); return Task.CompletedTask; });

        foreach (var who in new[] { m, intruder })
        {
            var c = await ClientAsync(_host, who);
            (await JsonAsync(await c.PostAsJsonAsync("/api/family/savings-grant", new { savingsAccountId = goal, memberUserId = intruder, role = "Editor" })))
                .GetProperty("status").GetString().Should().Be("NotOwner");
            (await JsonAsync(await c.PostAsJsonAsync("/api/family/debt-grant", new { debtId = debt, memberUserId = intruder })))
                .GetProperty("status").GetString().Should().Be("NotOwner");
            (await c.PostAsJsonAsync("/api/family/savings-role", new { savingsAccountId = goal, memberUserId = m, role = "Viewer" })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
            (await c.PostAsJsonAsync("/api/family/savings-revoke", new { savingsAccountId = goal, memberUserId = m })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
            (await c.PostAsJsonAsync("/api/family/debt-revoke", new { debtId = debt, memberUserId = m })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        }

        await using var db = await DbAsync();
        (await db.SavingsAccountMembers.Where(x => x.SavingsAccountId == goal).ToListAsync())
            .Should().ContainSingle().Which.Should().Match<SavingsAccountMember>(x => x.UserId == m && x.Role == SavingsAccountRole.Editor);
        (await db.DebtMembers.Where(x => x.DebtId == debt).ToListAsync()).Should().ContainSingle().Which.UserId.Should().Be(m);
    }

    [Fact]
    public async Task The_owner_changes_and_revokes_a_goal_and_removes_a_debt_member()
    {
        var (o, m, goal, debt) = await SeedPartnersAsync("ow");
        var c = await ClientAsync(_host, o);
        await c.PostAsJsonAsync("/api/family/savings-grant", new { savingsAccountId = goal, memberUserId = m, role = "Editor" });
        await c.PostAsJsonAsync("/api/family/debt-grant", new { debtId = debt, memberUserId = m });

        (await c.PostAsJsonAsync("/api/family/savings-role", new { savingsAccountId = goal, memberUserId = m, role = "Viewer" })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        await using (var db = await DbAsync())
            (await db.SavingsAccountMembers.SingleAsync(x => x.SavingsAccountId == goal)).Role.Should().Be(SavingsAccountRole.Viewer);
        (await c.PostAsJsonAsync("/api/family/savings-revoke", new { savingsAccountId = goal, memberUserId = m })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await c.PostAsJsonAsync("/api/family/debt-revoke", new { debtId = debt, memberUserId = m })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        await using var after = await DbAsync();
        (await after.SavingsAccountMembers.AnyAsync(x => x.SavingsAccountId == goal)).Should().BeFalse();
        (await after.DebtMembers.AnyAsync(x => x.DebtId == debt)).Should().BeFalse();
    }

    // ----- The accept page -----

    [Fact]
    public async Task Accept_page_sends_an_anonymous_visitor_to_sign_in_and_an_invitee_to_the_budgets_page()
    {
        var owner = await SeedUserAsync(_host, "pg-o");
        var guest = await SeedUserAsync(_host, "pg-g");
        var before = Mail.Sent.Count;
        await (await ClientAsync(_host, owner)).PostAsJsonAsync("/api/family/invite", new { email = "pg-g@example.test" });
        var token = FakeEmailSender.ExtractToken(Mail.Sent[before].Body);
        var url = $"/Account/Invitations/Accept?token={Uri.EscapeDataString(token)}";

        var anon = await _host.CreateClientAsync(null);
        var login = await anon.GetAsync(url);
        login.StatusCode.Should().Be(HttpStatusCode.Redirect);
        login.Headers.Location!.ToString().Should().Contain("Account/Login").And.Contain("ReturnUrl");

        var signedIn = await _host.CreateClientAsync(guest);
        var accepted = await signedIn.GetAsync(url);
        accepted.StatusCode.Should().Be(HttpStatusCode.Redirect);
        accepted.Headers.Location!.ToString().Should().Contain("/budgets").And.Contain("invitationAccepted=");
        await using var db = await DbAsync();
        (await db.BudgetShares.AnyAsync(s => s.OwnerUserId == owner && s.MemberUserId == guest)).Should().BeTrue();

        var again = await signedIn.GetAsync(url);
        again.Headers.Location!.ToString().Should().Contain("invitationStatus=alreadyAccepted");
    }

    [Fact]
    public async Task Accept_page_shows_an_inline_message_for_a_missing_or_unknown_token()
    {
        var guest = await SeedUserAsync(_host, "pgi-g");
        var c = await _host.CreateClientAsync(guest);

        var missing = await c.GetAsync("/Account/Invitations/Accept");
        missing.StatusCode.Should().Be(HttpStatusCode.OK);
        (await missing.Content.ReadAsStringAsync()).Should().Contain("missing its token");

        var unknown = await c.GetAsync("/Account/Invitations/Accept?token=nope");
        unknown.StatusCode.Should().Be(HttpStatusCode.OK);
        WebUtility.HtmlDecode(await unknown.Content.ReadAsStringAsync()).Should().Contain("Couldn't accept the invitation").And.Contain("isn't valid");
    }
}
