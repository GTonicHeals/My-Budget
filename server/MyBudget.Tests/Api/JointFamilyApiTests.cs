using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MyBudget.Tests.Infrastructure;
using MyBudget.Features.Budgeting.Domain;
using MyBudget.Features.Sharing.Domain;

namespace MyBudget.Tests.Api;

/// <summary>HTTP-level joint lifecycle: the family/joint endpoints, their error mapping, antiforgery, and the
/// joint block on GET /api/family. Never sends email (the host substitutes both senders).</summary>
public sealed class JointFamilyApiTests : IDisposable
{
    private readonly ApiTestHost H = new(createSchema: true);

    public void Dispose() => H.Dispose();

    private static async Task<JsonElement> JsonAsync(HttpResponseMessage res)
    {
        res.StatusCode.Should().Be(HttpStatusCode.OK, await res.Content.ReadAsStringAsync());
        return await res.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static async Task ShouldBeNoContent(HttpResponseMessage res) =>
        res.StatusCode.Should().Be(HttpStatusCode.NoContent, await res.Content.ReadAsStringAsync());

    private static async Task ShouldBeProblem(HttpResponseMessage res, HttpStatusCode code, string detail)
    {
        res.StatusCode.Should().Be(code);
        res.Content.Headers.ContentType!.MediaType.Should().Be("application/problem+json");
        (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("detail").GetString().Should().Be(detail);
    }

    /// <summary>L ("Alex") shares a Viewer budget with P ("Sam"), so they are confirmed partners; S is a stranger. No joint yet.</summary>
    private async Task<(string L, string P, string S, int LedgerGroceries)> SeedPair(string prefix)
    {
        var (l, p, s) = ($"{prefix}-L", $"{prefix}-P", $"{prefix}-S");
        Category groceries = null!;
        await H.SeedAsync(db =>
        {
            var lu = TestData.User(l); lu.DisplayName = "Alex";
            var pu = TestData.User(p); pu.DisplayName = "Sam";
            db.Users.AddRange(lu, pu, TestData.User(s));
            db.BudgetShares.Add(new BudgetShare { OwnerUserId = l, MemberUserId = p, Role = BudgetRole.Viewer, GrantedAt = DateTimeOffset.UnixEpoch });
            groceries = new Category { UserId = l, Name = "Groceries", Kind = CategoryKind.Expense };
            db.Categories.Add(groceries);
            return Task.CompletedTask;
        });
        return (l, p, s, groceries.Id);
    }

    private static object Propose(string partner, bool useMyBudget) => new { partnerUserId = partner, useMyBudget };

    [Fact]
    public async Task Propose_accept_flow_and_family_joint_block_both_sides()
    {
        var u = await SeedPair("jfa1");
        var p = await H.ClientForAsync(u.P);
        var l = await H.ClientForAsync(u.L);

        var before = await JsonAsync(await p.GetAsync("/api/family"));
        before.GetProperty("joint").ValueKind.Should().Be(JsonValueKind.Null);
        before.GetProperty("jointCandidates").EnumerateArray().Select(c => c.GetProperty("userId").GetString())
            .Should().Contain(u.L);

        await ShouldBeNoContent(await p.PostAsJsonAsync("/api/family/joint/propose", Propose(u.L, false)));

        var asL = (await JsonAsync(await l.GetAsync("/api/family"))).GetProperty("joint");
        asL.GetProperty("status").GetString().Should().Be("Proposed");
        asL.GetProperty("proposedByMe").GetBoolean().Should().BeFalse();
        asL.GetProperty("ledgerIsMine").GetBoolean().Should().BeTrue();
        asL.GetProperty("partnerName").GetString().Should().Be("Sam");

        await ShouldBeNoContent(await l.PostAsync("/api/family/joint/accept", null));

        var famP = await JsonAsync(await p.GetAsync("/api/family"));
        var asP = famP.GetProperty("joint");
        asP.GetProperty("status").GetString().Should().Be("Active");
        asP.GetProperty("partnerName").GetString().Should().Be("Alex");
        asP.GetProperty("ledgerIsMine").GetBoolean().Should().BeFalse();
        asP.GetProperty("proposedByMe").GetBoolean().Should().BeTrue();
        asP.GetProperty("id").GetInt32().Should().BeGreaterThan(0);
        asP.GetProperty("personalRecurringCount").GetInt32().Should().Be(0);
        asP.GetProperty("personalTransactionCountThisMonth").GetInt32().Should().Be(0);
        famP.GetProperty("jointCandidates").EnumerateArray().Should().BeEmpty();

        // End to end with the resolver: the partner's cap write lands in the ledger.
        var cap = await p.PostAsJsonAsync("/api/budget/cap",
            new { categoryId = u.LedgerGroceries, year = 2026, month = 11, limit = 600m, enableCarryOver = false });
        await ShouldBeNoContent(cap);
        (await H.QueryAsync(db => db.Budgets.SingleAsync(b => b.CategoryId == u.LedgerGroceries))).UserId.Should().Be(u.L);

        await ShouldBeNoContent(await p.PostAsync("/api/family/joint/leave", null));
        (await JsonAsync(await l.GetAsync("/api/family"))).GetProperty("joint").ValueKind.Should().Be(JsonValueKind.Null);
    }

    [Fact]
    public async Task Decline_and_cancel_endpoints_and_wrong_side_is_404()
    {
        var u = await SeedPair("jfa1b");
        var p = await H.ClientForAsync(u.P);
        var l = await H.ClientForAsync(u.L);

        await ShouldBeNoContent(await l.PostAsJsonAsync("/api/family/joint/propose", Propose(u.P, true)));
        await ShouldBeProblem(await l.PostAsync("/api/family/joint/accept", null), HttpStatusCode.NotFound,
            "There's no joint budget request to act on.");
        await ShouldBeNoContent(await p.PostAsync("/api/family/joint/decline", null));

        await ShouldBeNoContent(await l.PostAsJsonAsync("/api/family/joint/propose", Propose(u.P, true)));
        await ShouldBeNoContent(await l.PostAsync("/api/family/joint/cancel", null));
        (await H.QueryAsync(db => db.JointBudgets.AnyAsync(j => j.LedgerUserId == u.L))).Should().BeFalse();
    }

    [Fact]
    public async Task Joint_mutations_require_csrf()
    {
        var u = await SeedPair("jfa2");
        var raw = H.RawClientFor(u.L);
        foreach (var path in new[] { "accept", "decline", "cancel", "leave", "import-recurring" })
        {
            var res = await raw.PostAsync($"/api/family/joint/{path}", null);
            res.StatusCode.Should().Be(HttpStatusCode.BadRequest, path);
            (await res.Content.ReadAsStringAsync()).Should().Contain("Invalid or missing antiforgery token.");
        }
        var propose = await raw.PostAsJsonAsync("/api/family/joint/propose", Propose(u.P, true));
        propose.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await H.QueryAsync(db => db.JointBudgets.AnyAsync(j => j.LedgerUserId == u.L))).Should().BeFalse();
    }

    [Fact]
    public async Task Propose_to_non_partner_is_400()
    {
        var u = await SeedPair("jfa3");
        var l = await H.ClientForAsync(u.L);
        await ShouldBeProblem(await l.PostAsJsonAsync("/api/family/joint/propose", Propose(u.S, true)),
            HttpStatusCode.BadRequest, "You can only start a joint budget with a confirmed family partner.");
        await ShouldBeProblem(await l.PostAsJsonAsync("/api/family/joint/propose", Propose(u.L, true)),
            HttpStatusCode.BadRequest, "You can't start a joint budget with yourself.");
    }

    [Fact]
    public async Task Second_joint_is_409()
    {
        var u = await SeedPair("jfa4");
        var l = await H.ClientForAsync(u.L);
        var p = await H.ClientForAsync(u.P);
        await ShouldBeNoContent(await l.PostAsJsonAsync("/api/family/joint/propose", Propose(u.P, true)));
        await ShouldBeProblem(await p.PostAsJsonAsync("/api/family/joint/propose", Propose(u.L, true)),
            HttpStatusCode.Conflict, "One of you is already in a joint budget.");
    }

    [Fact]
    public async Task Import_recurring_returns_count()
    {
        var j = await JointSeed.SeedActiveAsync(H, "jfa5");
        var pFood = await H.QueryAsync(db => db.Categories.SingleAsync(c => c.UserId == j.Partner && c.Name == "P-Food"));
        await H.SeedAsync(db =>
        {
            db.RecurringTransactions.Add(new RecurringTransaction
            {
                UserId = j.Partner, CategoryId = pFood.Id, AmountMinor = 5000, Frequency = RecurrenceFrequency.Monthly,
                StartDate = new DateOnly(2026, 11, 1), NextDueDate = new DateOnly(2026, 12, 1),
            });
            return Task.CompletedTask;
        });
        var p = await H.ClientForAsync(j.Partner);

        (await JsonAsync(await p.GetAsync("/api/family"))).GetProperty("joint")
            .GetProperty("personalRecurringCount").GetInt32().Should().Be(1);

        (await JsonAsync(await p.PostAsync("/api/family/joint/import-recurring", null)))
            .GetProperty("count").GetInt32().Should().Be(1);
        (await H.QueryAsync(db => db.RecurringTransactions.SingleAsync(r => r.CreatedByUserId == j.Partner)))
            .UserId.Should().Be(j.Ledger);

        var l = await H.ClientForAsync(j.Ledger);
        await ShouldBeProblem(await l.PostAsync("/api/family/joint/import-recurring", null), HttpStatusCode.NotFound,
            "There's no joint budget request to act on.");
    }

    [Fact]
    public async Task Import_transactions_returns_count_and_rejects_future_date()
    {
        var j = await JointSeed.SeedActiveAsync(H, "jfa6");
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var pFood = await H.QueryAsync(db => db.Categories.SingleAsync(c => c.UserId == j.Partner && c.Name == "P-Food"));
        await H.SeedAsync(db =>
        {
            db.Transactions.Add(new Transaction { UserId = j.Partner, CategoryId = pFood.Id, AmountMinor = 1234, Date = today });
            return Task.CompletedTask;
        });
        var p = await H.ClientForAsync(j.Partner);

        (await JsonAsync(await p.GetAsync("/api/family"))).GetProperty("joint")
            .GetProperty("personalTransactionCountThisMonth").GetInt32().Should().Be(1);

        await ShouldBeProblem(
            await p.PostAsJsonAsync("/api/family/joint/import-transactions", new { since = today.AddDays(1).ToString("yyyy-MM-dd") }),
            HttpStatusCode.BadRequest, "Pick a date that isn't in the future.");

        (await JsonAsync(await p.PostAsJsonAsync("/api/family/joint/import-transactions",
            new { since = new DateOnly(today.Year, today.Month, 1).ToString("yyyy-MM-dd") })))
            .GetProperty("count").GetInt32().Should().Be(1);
        (await H.QueryAsync(db => db.Transactions.SingleAsync(t => t.AmountMinor == 1234 && t.CreatedByUserId == j.Partner)))
            .UserId.Should().Be(j.Ledger);

        var l = await H.ClientForAsync(j.Ledger);
        await ShouldBeProblem(
            await l.PostAsJsonAsync("/api/family/joint/import-transactions", new { since = today.ToString("yyyy-MM-dd") }),
            HttpStatusCode.NotFound, "There's no joint budget request to act on.");
    }

    [Fact]
    public async Task Import_transactions_without_since_is_400()
    {
        var j = await JointSeed.SeedActiveAsync(H, "jfa9");
        var pFood = await H.QueryAsync(db => db.Categories.SingleAsync(c => c.UserId == j.Partner && c.Name == "P-Food"));
        await H.SeedAsync(db =>
        {
            db.Transactions.Add(new Transaction { UserId = j.Partner, CategoryId = pFood.Id, AmountMinor = 777, Date = new DateOnly(2001, 1, 1) });
            return Task.CompletedTask;
        });
        var p = await H.ClientForAsync(j.Partner);

        await ShouldBeProblem(await p.PostAsJsonAsync("/api/family/joint/import-transactions", new { }),
            HttpStatusCode.BadRequest, "Pick a start date.");
        await ShouldBeProblem(await p.PostAsJsonAsync("/api/family/joint/import-transactions", new { since = "0001-01-01" }),
            HttpStatusCode.BadRequest, "Pick a start date.");
        (await H.QueryAsync(db => db.Transactions.SingleAsync(t => t.AmountMinor == 777))).UserId.Should().Be(j.Partner);
    }

    [Fact]
    public async Task Import_since_missing_or_future_is_400()
    {
        var j = await JointSeed.SeedActiveAsync(H, "jfa10");
        var p = await H.ClientForAsync(j.Partner);
        var tomorrow = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(1).ToString("yyyy-MM-dd");

        await ShouldBeProblem(await p.PostAsJsonAsync("/api/family/joint/import-transactions", new { }),
            HttpStatusCode.BadRequest, "Pick a start date.");
        await ShouldBeProblem(await p.PostAsJsonAsync("/api/family/joint/import-transactions", new { since = tomorrow }),
            HttpStatusCode.BadRequest, "Pick a date that isn't in the future.");
    }

    [Fact]
    public async Task Budget_revoke_on_active_joint_ends_it_and_removes_the_partners_access()
    {
        var j = await JointSeed.SeedActiveAsync(H, "jfa11");
        var l = await H.ClientForAsync(j.Ledger);
        var p = await H.ClientForAsync(j.Partner);
        (await p.GetAsync($"/api/budget/month?year=2026&month=11&ownerId={j.Ledger}")).StatusCode.Should().Be(HttpStatusCode.OK);

        await ShouldBeNoContent(await l.PostAsJsonAsync("/api/family/budget-revoke", new { memberUserId = j.Partner }));

        (await H.QueryAsync(db => db.JointBudgets.AnyAsync(x => x.LedgerUserId == j.Ledger))).Should().BeFalse();
        (await JsonAsync(await p.GetAsync("/api/family"))).GetProperty("joint").ValueKind.Should().Be(JsonValueKind.Null);
        (await p.GetAsync($"/api/budget/month?year=2026&month=11&ownerId={j.Ledger}")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Import_transactions_requires_csrf()
    {
        var j = await JointSeed.SeedActiveAsync(H, "jfa7");
        var raw = H.RawClientFor(j.Partner);
        var res = await raw.PostAsJsonAsync("/api/family/joint/import-transactions", new { since = "2026-11-01" });
        res.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await res.Content.ReadAsStringAsync()).Should().Contain("Invalid or missing antiforgery token.");
    }

    [Fact]
    public async Task Family_payload_never_contains_an_email()
    {
        var u = await SeedPair("jfa8");
        var p = await H.ClientForAsync(u.P);
        var l = await H.ClientForAsync(u.L);

        // P's candidates (incoming share from L) and, after proposing, both sides' joint block.
        (await p.GetStringAsync("/api/family")).Should().NotContain("@");
        await ShouldBeNoContent(await p.PostAsJsonAsync("/api/family/joint/propose", Propose(u.L, false)));
        (await p.GetStringAsync("/api/family")).Should().NotContain("@");
        (await l.GetStringAsync("/api/family")).Should().NotContain("@");
    }
}
