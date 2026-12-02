using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using MyBudget.Data;
using MyBudget.Features.Budgeting.Domain;
using MyBudget.Tests.Infrastructure;

namespace MyBudget.Tests.Api;

[Collection(ApiHostCollection.Name)]
public sealed class SavingsApiTests : IDisposable
{
    // "Today" for these tests: 2026-11-15 (UTC), so transfers land in November 2026.
    private readonly ApiTestHost _host = new(createSchema: true, configureServices: s =>
        s.AddSingleton<TimeProvider>(new FixedTimeProvider(new DateTimeOffset(2026, 11, 15, 12, 0, 0, TimeSpan.Zero))));

    public void Dispose() => _host.Dispose();

    private static readonly string[] StateFields = ["accounts", "archived", "checkingMinor", "destinations"];
    private static readonly string[] GoalFields =
        ["id", "name", "balanceMinor", "targetMinor", "progress", "remainingMinor", "isOwned", "isArchived", "currency"];
    private static readonly string[] DestinationFields = ["id", "name", "isOwned", "ownerDisplayName"];
    private static readonly string[] ContributionFields = ["id", "amountMinor", "date", "source", "note"];

    private async Task<HttpClient> CsrfClientAsync(string userId)
    {
        await _host.SeedAsync(db =>
        {
            if (!db.Users.Any(u => u.Id == userId))
                db.Users.Add(new AppUser { Id = userId, UserName = userId, NormalizedUserName = userId.ToUpperInvariant() });
            return Task.CompletedTask;
        });
        var client = await _host.CreateClientAsync(userId);
        client.DefaultRequestHeaders.Add("X-CSRF-TOKEN", await _host.GetCsrfTokenAsync(client));
        return client;
    }

    private async Task<AppDbContext> DbAsync() =>
        await _host.Services.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync();

    private static string[] Names(JsonElement e) => e.EnumerateObject().Select(p => p.Name).ToArray();

    private static async Task<JsonElement> StateAsync(HttpClient c) => await c.GetFromJsonAsync<JsonElement>("/api/savings");

    private static async Task<int> CategoryIdAsync(HttpClient client, string name)
    {
        var list = await client.GetFromJsonAsync<JsonElement>("/api/categories");
        return list.EnumerateArray().Single(c => c.GetProperty("name").GetString() == name).GetProperty("id").GetInt32();
    }

    private static async Task<int> CreateGoalAsync(HttpClient client, string name, decimal? target = null)
    {
        var res = await client.PostAsJsonAsync("/api/savings", new { name, target });
        res.StatusCode.Should().Be(HttpStatusCode.OK);
        return (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();
    }

    private static async Task AddIncomeAsync(HttpClient client, decimal amount, string date = "2026-11-10")
    {
        var salary = await CategoryIdAsync(client, "Salary");
        (await client.PostAsJsonAsync("/api/transactions", new { amount, categoryId = salary, date }))
            .StatusCode.Should().Be(HttpStatusCode.OK);
    }

    private static Task<HttpResponseMessage> Adjust(HttpClient c, int id, decimal amount, bool withdrawal = false, string date = "2026-11-12") =>
        c.PostAsJsonAsync($"/api/savings/{id}/adjust", new { amount, date, isWithdrawal = withdrawal, note = (string?)null });

    private static object Transfer(string kind, int from, int to, decimal amount, string? memo = null) =>
        new { sourceKind = kind, fromAccountId = from, toAccountId = to, amount, memo };

    private static async Task<string> DetailAsync(HttpResponseMessage res) =>
        (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("detail").GetString()!;

    private static async Task<JsonElement> GoalAsync(HttpClient c, int id)
    {
        var s = await StateAsync(c);
        return s.GetProperty("accounts").EnumerateArray().Concat(s.GetProperty("archived").EnumerateArray())
            .Single(g => g.GetProperty("id").GetInt32() == id);
    }

    private static async Task<long> BalanceAsync(HttpClient c, int id) => (await GoalAsync(c, id)).GetProperty("balanceMinor").GetInt64();

    private async Task AssertBalanceEqualsContributionSumAsync(int goalId)
    {
        await using var db = await DbAsync();
        var goal = await db.SavingsAccounts.SingleAsync(g => g.Id == goalId);
        var sum = await db.SavingsContributions.Where(c => c.SavingsAccountId == goalId).SumAsync(c => (long?)c.AmountMinor) ?? 0;
        goal.CurrentBalanceMinor.Should().Be(sum);
    }

    [Fact]
    public async Task Savings_state_json_matches_contract()
    {
        var client = await CsrfClientAsync("user-a");
        await CreateGoalAsync(client, "Open ended");
        var targeted = await CreateGoalAsync(client, "Trip", 200m);
        await Adjust(client, targeted, 50m);
        var archived = await CreateGoalAsync(client, "Old");
        await client.PostAsync($"/api/savings/{archived}/archive", null);

        var state = await StateAsync(client);

        Names(state).Should().BeEquivalentTo(StateFields);
        state.GetProperty("checkingMinor").GetInt64().Should().Be(0);
        var open = state.GetProperty("accounts").EnumerateArray().Single(g => g.GetProperty("name").GetString() == "Open ended");
        Names(open).Should().BeEquivalentTo(GoalFields);
        open.GetProperty("isOwned").GetBoolean().Should().BeTrue();
        open.GetProperty("isArchived").GetBoolean().Should().BeFalse();
        open.GetProperty("currency").GetString().Should().Be("CAD");
        open.GetProperty("targetMinor").ValueKind.Should().Be(JsonValueKind.Null);
        open.GetProperty("progress").ValueKind.Should().Be(JsonValueKind.Null);
        open.GetProperty("remainingMinor").ValueKind.Should().Be(JsonValueKind.Null);
        var trip = state.GetProperty("accounts").EnumerateArray().Single(g => g.GetProperty("name").GetString() == "Trip");
        trip.GetProperty("balanceMinor").GetInt64().Should().Be(5_000);
        trip.GetProperty("targetMinor").GetInt64().Should().Be(20_000);
        trip.GetProperty("progress").GetDouble().Should().Be(0.25);
        trip.GetProperty("remainingMinor").GetInt64().Should().Be(15_000);
        state.GetProperty("archived").EnumerateArray().Single().GetProperty("isArchived").GetBoolean().Should().BeTrue();

        var dests = state.GetProperty("destinations").EnumerateArray().ToList();
        dests.Should().HaveCount(2, "only the caller's active goals");
        dests.Should().AllSatisfy(d =>
        {
            Names(d).Should().BeEquivalentTo(DestinationFields);
            d.GetProperty("isOwned").GetBoolean().Should().BeTrue();
            d.GetProperty("ownerDisplayName").ValueKind.Should().Be(JsonValueKind.Null);
        });
    }

    [Fact]
    public async Task Contributions_json_matches_contract()
    {
        var client = await CsrfClientAsync("user-a");
        var id = await CreateGoalAsync(client, "Trip");
        await client.PostAsJsonAsync($"/api/savings/{id}/adjust", new { amount = 20m, date = "2026-11-01", isWithdrawal = false, note = "first" });
        await Adjust(client, id, 5m, withdrawal: true, date: "2026-11-02");

        var rows = (await client.GetFromJsonAsync<JsonElement>($"/api/savings/{id}/contributions")).EnumerateArray().ToList();

        rows.Should().HaveCount(2);
        rows.Should().AllSatisfy(r => Names(r).Should().BeEquivalentTo(ContributionFields));
        rows[0].GetProperty("date").GetString().Should().Be("2026-11-02");
        rows[0].GetProperty("amountMinor").GetInt64().Should().Be(-500);
        rows[0].GetProperty("source").ValueKind.Should().Be(JsonValueKind.String);
        rows[0].GetProperty("source").GetString().Should().Be("Manual");
        rows[0].GetProperty("note").ValueKind.Should().Be(JsonValueKind.Null);
        rows[1].GetProperty("note").GetString().Should().Be("first");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Create_without_name_is_400_with_source_message(string? name)
    {
        var client = await CsrfClientAsync("user-a");

        var res = await client.PostAsJsonAsync("/api/savings", new { name, target = (decimal?)null });

        res.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await DetailAsync(res)).Should().Be("Give the account a name.");
        (await StateAsync(client)).GetProperty("accounts").GetArrayLength().Should().Be(0);
    }

    [Fact]
    public async Task Create_and_update_treat_a_zero_target_as_open_ended_and_trim_the_name()
    {
        var client = await CsrfClientAsync("user-a");
        var id = await CreateGoalAsync(client, "  Fund  ", 0m);
        (await GoalAsync(client, id)).GetProperty("targetMinor").ValueKind.Should().Be(JsonValueKind.Null);
        (await GoalAsync(client, id)).GetProperty("name").GetString().Should().Be("Fund");

        (await client.PutAsJsonAsync($"/api/savings/{id}", new { name = "Fund 2", target = 99.5m }))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await GoalAsync(client, id)).GetProperty("targetMinor").GetInt64().Should().Be(9_950);

        (await client.PutAsJsonAsync($"/api/savings/{id}", new { name = "Fund 2", target = 0m }))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await GoalAsync(client, id)).GetProperty("targetMinor").ValueKind.Should().Be(JsonValueKind.Null);

        var blank = await client.PutAsJsonAsync($"/api/savings/{id}", new { name = " ", target = 5m });
        blank.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await DetailAsync(blank)).Should().Be("Give the account a name.");
    }

    [Fact]
    public async Task Adjust_deposit_and_withdrawal_keep_balance_equal_to_contribution_sum()
    {
        var client = await CsrfClientAsync("user-a");
        var id = await CreateGoalAsync(client, "Trip");

        (await Adjust(client, id, 200m)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        await AssertBalanceEqualsContributionSumAsync(id);
        (await Adjust(client, id, 50.25m, withdrawal: true)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        await AssertBalanceEqualsContributionSumAsync(id);

        (await BalanceAsync(client, id)).Should().Be(14_975);
        await using var db = await DbAsync();
        // Each manual movement is mirrored in the ledger as a Transfer, so it is never income or spending.
        var types = await db.Transactions.Where(t => t.UserId == "user-a").Select(t => t.Type).ToListAsync();
        types.Should().HaveCount(2);
        types.Should().AllBeEquivalentTo(TransactionType.Transfer);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    public async Task Adjust_with_a_non_positive_amount_is_400_and_changes_nothing(int amount)
    {
        var client = await CsrfClientAsync("user-a");
        var id = await CreateGoalAsync(client, "Trip");

        var res = await Adjust(client, id, amount);

        res.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await DetailAsync(res)).Should().Be("Enter a positive amount.");
        (await BalanceAsync(client, id)).Should().Be(0);
    }

    [Fact]
    public async Task Sub_cent_amounts_are_400_on_every_dollar_input_and_change_nothing()
    {
        var client = await CsrfClientAsync("user-a");
        await AddIncomeAsync(client, 1000m);
        var id = await CreateGoalAsync(client, "Trip", 100m);
        var other = await CreateGoalAsync(client, "Other");
        await Adjust(client, id, 10m);
        const string message = "Amount can have at most two decimal places.";

        var responses = new[]
        {
            await client.PostAsJsonAsync("/api/savings", new { name = "X", target = 1.234m }),
            await client.PutAsJsonAsync($"/api/savings/{id}", new { name = "Trip", target = 1.234m }),
            await Adjust(client, id, 1.234m),
            await client.PostAsJsonAsync($"/api/savings/{id}/reconcile", new { actualBalance = 1.234m, date = "2026-11-12" }),
            await client.PostAsJsonAsync("/api/savings/transfer", Transfer("Checking", 0, id, 1.234m)),
            await client.PostAsJsonAsync("/api/savings/transfer", Transfer("Savings", id, other, 1.234m)),
        };

        foreach (var res in responses)
        {
            res.StatusCode.Should().Be(HttpStatusCode.BadRequest);
            (await DetailAsync(res)).Should().Be(message);
        }
        (await BalanceAsync(client, id)).Should().Be(1_000);
        (await GoalAsync(client, id)).GetProperty("targetMinor").GetInt64().Should().Be(10_000);
        (await StateAsync(client)).GetProperty("accounts").GetArrayLength().Should().Be(2);
    }

    [Fact]
    public async Task Withdraw_more_than_balance_behaviour_is_pinned_it_goes_negative_with_204()
    {
        // Pinned source behaviour: a withdrawal is neither clamped nor rejected.
        var client = await CsrfClientAsync("user-a");
        var id = await CreateGoalAsync(client, "Small", 100m);
        await Adjust(client, id, 10m);

        (await Adjust(client, id, 25m, withdrawal: true)).StatusCode.Should().Be(HttpStatusCode.NoContent);

        var goal = await GoalAsync(client, id);
        goal.GetProperty("balanceMinor").GetInt64().Should().Be(-1_500);
        goal.GetProperty("progress").GetDouble().Should().Be(0);
        await AssertBalanceEqualsContributionSumAsync(id);
    }

    [Fact]
    public async Task Edit_contribution_rebalances_and_keeps_balance_equal_to_contribution_sum()
    {
        var client = await CsrfClientAsync("user-a");
        var id = await CreateGoalAsync(client, "Trip");
        await Adjust(client, id, 200m);
        var contributionId = (await client.GetFromJsonAsync<JsonElement>($"/api/savings/{id}/contributions"))
            .EnumerateArray().Single().GetProperty("id").GetInt32();

        var res = await client.PutAsJsonAsync($"/api/savings/contributions/{contributionId}",
            new { amount = 80m, date = "2026-11-13", isWithdrawal = true, note = "fixed" });

        res.StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await BalanceAsync(client, id)).Should().Be(-8_000);
        await AssertBalanceEqualsContributionSumAsync(id);
        var row = (await client.GetFromJsonAsync<JsonElement>($"/api/savings/{id}/contributions")).EnumerateArray().Single();
        row.GetProperty("note").GetString().Should().Be("fixed");
        row.GetProperty("date").GetString().Should().Be("2026-11-13");
    }

    [Fact]
    public async Task Edit_system_contribution_is_400()
    {
        var client = await CsrfClientAsync("user-a");
        var id = await CreateGoalAsync(client, "Trip");
        (await client.PostAsJsonAsync($"/api/savings/{id}/reconcile", new { actualBalance = 80m, date = "2026-11-12" }))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);
        var contributionId = (await client.GetFromJsonAsync<JsonElement>($"/api/savings/{id}/contributions"))
            .EnumerateArray().Single().GetProperty("id").GetInt32();

        var res = await client.PutAsJsonAsync($"/api/savings/contributions/{contributionId}",
            new { amount = 5m, date = "2026-11-12", isWithdrawal = false, note = (string?)null });

        res.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await DetailAsync(res)).Should().Be("Couldn't update that — the entry may be system-generated or unavailable.");
        (await BalanceAsync(client, id)).Should().Be(8_000);
        await AssertBalanceEqualsContributionSumAsync(id);
    }

    [Fact]
    public async Task Reconcile_posts_signed_reconciliation_row()
    {
        var client = await CsrfClientAsync("user-a");
        var id = await CreateGoalAsync(client, "Trip");
        await Adjust(client, id, 100m);

        (await client.PostAsJsonAsync($"/api/savings/{id}/reconcile", new { actualBalance = 150m, date = "2026-11-12" }))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await client.PostAsJsonAsync($"/api/savings/{id}/reconcile", new { actualBalance = 30m, date = "2026-11-13" }))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);

        var rows = (await client.GetFromJsonAsync<JsonElement>($"/api/savings/{id}/contributions")).EnumerateArray()
            .Where(r => r.GetProperty("source").GetString() == "Reconciliation")
            .Select(r => r.GetProperty("amountMinor").GetInt64()).ToList();
        rows.Should().BeEquivalentTo([-12_000L, 5_000L]);
        (await BalanceAsync(client, id)).Should().Be(3_000);
        await AssertBalanceEqualsContributionSumAsync(id);
    }

    [Fact]
    public async Task Reconcile_to_a_negative_balance_clamps_the_goal_to_zero_with_204()
    {
        // Pinned source behaviour: only Checking may reconcile below zero; a goal is clamped to 0.
        var client = await CsrfClientAsync("user-a");
        var id = await CreateGoalAsync(client, "Trip");
        await Adjust(client, id, 40m);

        (await client.PostAsJsonAsync($"/api/savings/{id}/reconcile", new { actualBalance = -25m, date = "2026-11-12" }))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);

        (await BalanceAsync(client, id)).Should().Be(0);
        await AssertBalanceEqualsContributionSumAsync(id);
    }

    [Fact]
    public async Task Transfer_checking_to_goal_lowers_checking_and_raises_goal()
    {
        var client = await CsrfClientAsync("user-a");
        await AddIncomeAsync(client, 1000m);
        var id = await CreateGoalAsync(client, "Trip");
        (await StateAsync(client)).GetProperty("checkingMinor").GetInt64().Should().Be(100_000);

        var res = await client.PostAsJsonAsync("/api/savings/transfer", Transfer("Checking", 0, id, 300m, "set aside"));

        res.StatusCode.Should().Be(HttpStatusCode.NoContent);
        var state = await StateAsync(client);
        state.GetProperty("checkingMinor").GetInt64().Should().Be(70_000);
        (await BalanceAsync(client, id)).Should().Be(30_000);
        var row = (await client.GetFromJsonAsync<JsonElement>($"/api/savings/{id}/contributions")).EnumerateArray().Single();
        row.GetProperty("source").GetString().Should().Be("IncomeAllocation");
        row.GetProperty("note").GetString().Should().Be("set aside");
        await AssertBalanceEqualsContributionSumAsync(id);
    }

    [Fact]
    public async Task Transfer_goal_to_goal_moves_balance()
    {
        var client = await CsrfClientAsync("user-a");
        await AddIncomeAsync(client, 1000m);
        var a = await CreateGoalAsync(client, "A");
        var b = await CreateGoalAsync(client, "B");
        await Adjust(client, a, 300m);

        var res = await client.PostAsJsonAsync("/api/savings/transfer", Transfer("Savings", a, b, 100m));

        res.StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await BalanceAsync(client, a)).Should().Be(20_000);
        (await BalanceAsync(client, b)).Should().Be(10_000);
        (await StateAsync(client)).GetProperty("checkingMinor").GetInt64().Should().Be(100_000, "goal to goal never touches Checking");
        var leg = (await client.GetFromJsonAsync<JsonElement>($"/api/savings/{b}/contributions")).EnumerateArray().Single();
        leg.GetProperty("source").GetString().Should().Be("Transfer");
        leg.GetProperty("note").GetString().Should().Be("Transfer from A");
        await AssertBalanceEqualsContributionSumAsync(a);
        await AssertBalanceEqualsContributionSumAsync(b);
    }

    [Fact]
    public async Task Transfer_more_than_source_holds_behaviour_is_pinned_400_not_clamped()
    {
        // Pinned source behaviour: both sources reject an over-limit move with 400 and change nothing.
        var client = await CsrfClientAsync("user-a");
        await AddIncomeAsync(client, 500m);
        var a = await CreateGoalAsync(client, "A");
        var b = await CreateGoalAsync(client, "B");
        await Adjust(client, a, 50m);

        var overGoal = await client.PostAsJsonAsync("/api/savings/transfer", Transfer("Savings", a, b, 50.01m));
        var overChecking = await client.PostAsJsonAsync("/api/savings/transfer", Transfer("Checking", 0, b, 500.01m));

        overGoal.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await DetailAsync(overGoal)).Should().Be("Insufficient funds in A. Available: $50.00.");
        overChecking.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await DetailAsync(overChecking)).Should().Be("Insufficient checking balance. Available: $500.00.");
        (await BalanceAsync(client, a)).Should().Be(5_000);
        (await BalanceAsync(client, b)).Should().Be(0);
        (await StateAsync(client)).GetProperty("checkingMinor").GetInt64().Should().Be(50_000);
        // Moving exactly everything is allowed.
        (await client.PostAsJsonAsync("/api/savings/transfer", Transfer("Checking", 0, b, 500m))).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await client.PostAsJsonAsync("/api/savings/transfer", Transfer("Savings", a, b, 50m))).StatusCode.Should().Be(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task Transfer_with_a_non_positive_amount_or_same_goal_is_400()
    {
        var client = await CsrfClientAsync("user-a");
        var a = await CreateGoalAsync(client, "A");

        var zero = await client.PostAsJsonAsync("/api/savings/transfer", Transfer("Checking", 0, a, 0m));
        var same = await client.PostAsJsonAsync("/api/savings/transfer", Transfer("Savings", a, a, 5m));

        zero.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await DetailAsync(zero)).Should().Be("Enter a positive amount to allocate.");
        same.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await DetailAsync(same)).Should().Be("Choose two different accounts.");
    }

    [Fact]
    public async Task Transfer_does_not_change_budget_month_income_or_spent()
    {
        var client = await CsrfClientAsync("user-a");
        await AddIncomeAsync(client, 1000m);
        var groceries = await CategoryIdAsync(client, "Groceries");
        await client.PostAsJsonAsync("/api/transactions", new { amount = 100m, categoryId = groceries, date = "2026-11-11" });
        await client.PostAsJsonAsync("/api/budget/cap", new { categoryId = groceries, year = 2026, month = 11, limit = 400m, enableCarryOver = true, ownerId = (string?)null });
        var id = await CreateGoalAsync(client, "Trip");
        var before = await client.GetStringAsync("/api/budget/month?year=2026&month=11");
        var checkingBefore = (await StateAsync(client)).GetProperty("checkingMinor").GetInt64();

        (await client.PostAsJsonAsync("/api/savings/transfer", Transfer("Checking", 0, id, 300m))).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await Adjust(client, id, 20m)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await Adjust(client, id, 5m, withdrawal: true)).StatusCode.Should().Be(HttpStatusCode.NoContent);

        var afterJson = await client.GetStringAsync("/api/budget/month?year=2026&month=11");
        var month = JsonDocument.Parse(afterJson).RootElement;
        var earlier = JsonDocument.Parse(before).RootElement;
        month.GetProperty("incomeMinor").GetInt64().Should().Be(100_000);
        month.GetProperty("spentMinor").GetInt64().Should().Be(10_000);
        foreach (var field in new[] { "netMinor", "budgetedMinor", "leftToSpendMinor", "unbudgetedSpentMinor" })
            month.GetProperty(field).GetInt64().Should().Be(earlier.GetProperty(field).GetInt64(), field);
        // The auto-created "Savings Transfer" category may appear as a new row, but it has no spending; every
        // category that existed before (spent, Cap, carry-over) is untouched.
        static Dictionary<string, string> Rows(JsonElement m) => m.GetProperty("groups").EnumerateArray()
            .SelectMany(g => g.GetProperty("categories").EnumerateArray())
            .ToDictionary(r => r.GetProperty("name").GetString()!, r => r.GetRawText());
        var rowsBefore = Rows(earlier);
        var rowsAfter = Rows(month);
        foreach (var (name, row) in rowsBefore)
            rowsAfter[name].Should().Be(row, name);
        foreach (var name in rowsAfter.Keys.Except(rowsBefore.Keys))
            JsonDocument.Parse(rowsAfter[name]).RootElement.GetProperty("spentMinor").GetInt64().Should().Be(0, name);
        (await StateAsync(client)).GetProperty("checkingMinor").GetInt64().Should().Be(checkingBefore - 30_000);
        await using var db = await DbAsync();
        (await db.Transactions.CountAsync(t => t.Type == TransactionType.Transfer && t.Date >= new DateOnly(2026, 11, 1)))
            .Should().BeGreaterThan(0, "the transfers did post ledger rows in the month under test");
    }

    [Fact]
    public async Task Transfer_to_archived_or_foreign_goal_is_rejected_and_changes_nothing()
    {
        var a = await CsrfClientAsync("user-a");
        await AddIncomeAsync(a, 1000m);
        var live = await CreateGoalAsync(a, "Live");
        await Adjust(a, live, 100m);
        var archived = await CreateGoalAsync(a, "Archived");
        await a.PostAsync($"/api/savings/{archived}/archive", null);
        var b = await CsrfClientAsync("user-b");
        var foreign = await CreateGoalAsync(b, "Theirs");
        await Adjust(b, foreign, 100m);

        var attempts = new[]
        {
            Transfer("Checking", 0, archived, 10m),
            Transfer("Checking", 0, foreign, 10m),
            Transfer("Savings", live, archived, 10m),
            Transfer("Savings", live, foreign, 10m),
            Transfer("Savings", foreign, live, 10m),
            Transfer("Savings", archived, live, 10m),
            Transfer("Checking", 0, 99999, 10m),
        };
        foreach (var body in attempts)
            (await a.PostAsJsonAsync("/api/savings/transfer", body)).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        (await BalanceAsync(a, live)).Should().Be(10_000);
        (await BalanceAsync(b, foreign)).Should().Be(10_000);
        (await BalanceAsync(a, archived)).Should().Be(0);
        (await StateAsync(a)).GetProperty("checkingMinor").GetInt64().Should().Be(100_000);
        await using var db = await DbAsync();
        (await db.SavingsContributions.CountAsync()).Should().Be(2, "only the two setup deposits");
        (await db.Transactions.CountAsync(t => t.Type == TransactionType.Transfer)).Should().Be(2, "only the two setup deposits");
    }

    [Fact]
    public async Task Archive_restore_and_destinations_follow_the_goal_state()
    {
        var client = await CsrfClientAsync("user-a");
        var id = await CreateGoalAsync(client, "Trip");

        (await client.PostAsync($"/api/savings/{id}/archive", null)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        var archivedState = await StateAsync(client);
        archivedState.GetProperty("accounts").GetArrayLength().Should().Be(0);
        archivedState.GetProperty("destinations").GetArrayLength().Should().Be(0);

        (await client.PostAsync($"/api/savings/{id}/restore", null)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        var restored = await StateAsync(client);
        restored.GetProperty("accounts").GetArrayLength().Should().Be(1);
        restored.GetProperty("archived").GetArrayLength().Should().Be(0);
        restored.GetProperty("destinations").GetArrayLength().Should().Be(1);
    }

    private static async Task<long> NetWorthAsync(HttpClient c) =>
        (await c.GetFromJsonAsync<JsonElement>("/api/accounts")).GetProperty("netWorthMinor").GetInt64();

    private static async Task<long> CheckingAsync(HttpClient c) =>
        (await StateAsync(c)).GetProperty("checkingMinor").GetInt64();

    [Fact]
    public async Task Delete_goal_moves_only_its_balance_back_to_checking_after_a_goal_to_goal_transfer()
    {
        var client = await CsrfClientAsync("del-a2b");
        await AddIncomeAsync(client, 1000m);
        var a = await CreateGoalAsync(client, "A");
        var b = await CreateGoalAsync(client, "B");
        (await client.PostAsJsonAsync("/api/savings/transfer", Transfer("Checking", 0, a, 300m))).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await client.PostAsJsonAsync("/api/savings/transfer", Transfer("Savings", a, b, 300m))).StatusCode.Should().Be(HttpStatusCode.NoContent);
        var checkingBefore = await CheckingAsync(client);
        var netWorthBefore = await NetWorthAsync(client);
        checkingBefore.Should().Be(70_000);
        await client.PostAsync($"/api/savings/{a}/archive", null);

        (await client.DeleteAsync($"/api/savings/{a}")).StatusCode.Should().Be(HttpStatusCode.NoContent);

        (await CheckingAsync(client)).Should().Be(checkingBefore, "goal A was empty, so nothing returns to Checking");
        (await NetWorthAsync(client)).Should().Be(netWorthBefore);
        (await BalanceAsync(client, b)).Should().Be(30_000);
        await using var db = await DbAsync();
        var variance = await db.Transactions.Include(t => t.Category)
            .SingleAsync(t => t.UserId == "del-a2b" && t.Category.Name == "Reconciliation (Debit)");
        variance.AmountMinor.Should().Be(30_000);
        variance.Type.Should().Be(TransactionType.Standard);
        variance.Date.Should().Be(new DateOnly(2026, 11, 15));
        variance.Category.IsArchived.Should().BeTrue();
    }

    [Fact]
    public async Task Delete_goal_moves_only_its_balance_back_to_checking_for_a_paycheck_funded_goal()
    {
        var client = await CsrfClientAsync("del-pay");
        await AddIncomeAsync(client, 1000m);
        var goal = await CreateGoalAsync(client, "Paycheck pot");
        await _host.SeedAsync(async db =>
        {
            db.SavingsContributions.Add(new MyBudget.Features.Savings.Domain.SavingsContribution
            {
                UserId = "del-pay", SavingsAccountId = goal, AmountMinor = 5_000, Date = new DateOnly(2026, 11, 10),
                Source = MyBudget.Features.Savings.Domain.SavingsContributionSource.Paycheck,
            });
            (await db.SavingsAccounts.SingleAsync(g => g.Id == goal)).CurrentBalanceMinor = 5_000;
            await db.SaveChangesAsync();
        });
        await AssertBalanceEqualsContributionSumAsync(goal);
        var checkingBefore = await CheckingAsync(client);
        var netWorthBefore = await NetWorthAsync(client);
        await client.PostAsync($"/api/savings/{goal}/archive", null);

        (await client.DeleteAsync($"/api/savings/{goal}")).StatusCode.Should().Be(HttpStatusCode.NoContent);

        (await CheckingAsync(client)).Should().Be(checkingBefore + 5_000, "the goal's balance returns to Checking");
        (await NetWorthAsync(client)).Should().Be(netWorthBefore);
        await using var db = await DbAsync();
        (await db.Transactions.Include(t => t.Category)
            .SingleAsync(t => t.UserId == "del-pay" && t.Category.Name == "Reconciliation (Credit)"))
            .AmountMinor.Should().Be(5_000);
    }

    [Fact]
    public async Task Delete_empty_goal_with_no_allocations_leaves_checking_and_posts_nothing()
    {
        var client = await CsrfClientAsync("del-empty");
        await AddIncomeAsync(client, 1000m);
        var goal = await CreateGoalAsync(client, "Nothing");
        await client.PostAsync($"/api/savings/{goal}/archive", null);

        (await client.DeleteAsync($"/api/savings/{goal}")).StatusCode.Should().Be(HttpStatusCode.NoContent);

        (await CheckingAsync(client)).Should().Be(100_000);
        await using var db = await DbAsync();
        (await db.Transactions.CountAsync(t => t.UserId == "del-empty")).Should().Be(1);
    }

    [Fact]
    public async Task Adjust_on_an_archived_goal_is_400_but_editing_an_existing_contribution_still_works()
    {
        var client = await CsrfClientAsync("arch-adj");
        var goal = await CreateGoalAsync(client, "Old");
        (await Adjust(client, goal, 20m)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        var rowId = (await client.GetFromJsonAsync<JsonElement>($"/api/savings/{goal}/contributions"))
            .EnumerateArray().Single().GetProperty("id").GetInt32();
        await client.PostAsync($"/api/savings/{goal}/archive", null);

        foreach (var withdrawal in new[] { false, true })
        {
            var res = await Adjust(client, goal, 5m, withdrawal);
            res.StatusCode.Should().Be(HttpStatusCode.BadRequest);
            (await DetailAsync(res)).Should().Be("This savings goal is archived. Restore it before adding or withdrawing.");
        }
        (await BalanceAsync(client, goal)).Should().Be(2_000);
        (await client.GetFromJsonAsync<JsonElement>($"/api/savings/{goal}/contributions")).GetArrayLength().Should().Be(1);

        var edit = await client.PutAsJsonAsync($"/api/savings/contributions/{rowId}",
            new { amount = 30m, date = "2026-11-12", isWithdrawal = false, note = (string?)null });
        edit.StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await BalanceAsync(client, goal)).Should().Be(3_000);
        await AssertBalanceEqualsContributionSumAsync(goal);
    }

    [Fact]
    public async Task Adjust_and_edit_contribution_without_a_date_are_400_and_write_nothing()
    {
        var client = await CsrfClientAsync("nodate-sav");
        var goal = await CreateGoalAsync(client, "Trip");
        (await Adjust(client, goal, 10m)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        var rowId = (await client.GetFromJsonAsync<JsonElement>($"/api/savings/{goal}/contributions"))
            .EnumerateArray().Single().GetProperty("id").GetInt32();

        var adjust = await client.PostAsJsonAsync($"/api/savings/{goal}/adjust", new { amount = 5m, isWithdrawal = false });
        var edit = await client.PutAsJsonAsync($"/api/savings/contributions/{rowId}", new { amount = 99m, isWithdrawal = false });

        adjust.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await DetailAsync(adjust)).Should().Be("Pick a date.");
        edit.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await DetailAsync(edit)).Should().Be("Pick a date.");
        (await BalanceAsync(client, goal)).Should().Be(1_000);
        var rows = await client.GetFromJsonAsync<JsonElement>($"/api/savings/{goal}/contributions");
        rows.GetArrayLength().Should().Be(1);
        rows[0].GetProperty("amountMinor").GetInt64().Should().Be(1_000);
        await AssertBalanceEqualsContributionSumAsync(goal);
    }

    [Fact]
    public async Task Delete_requires_archived()
    {
        var client = await CsrfClientAsync("user-a");
        var id = await CreateGoalAsync(client, "Trip");
        await Adjust(client, id, 10m);

        (await client.DeleteAsync($"/api/savings/{id}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await BalanceAsync(client, id)).Should().Be(1_000);

        await client.PostAsync($"/api/savings/{id}/archive", null);
        (await client.DeleteAsync($"/api/savings/{id}")).StatusCode.Should().Be(HttpStatusCode.NoContent);

        var state = await StateAsync(client);
        state.GetProperty("accounts").GetArrayLength().Should().Be(0);
        state.GetProperty("archived").GetArrayLength().Should().Be(0);
        await using var db = await DbAsync();
        (await db.SavingsContributions.AnyAsync()).Should().BeFalse();
        (await db.Transactions.Include(t => t.Category).Where(t => t.UserId == "user-a").ToListAsync())
            .Should().ContainSingle("the mirror rows go with the goal; only the balance returning to Checking remains")
            .Which.Category.Name.Should().Be("Reconciliation (Credit)");
    }

    [Fact]
    public async Task Foreign_goal_id_on_every_route_is_404_or_400_and_changes_nothing()
    {
        var owner = await CsrfClientAsync("user-b");
        var goal = await CreateGoalAsync(owner, "Theirs", 100m);
        await Adjust(owner, goal, 50m);
        var contribution = (await owner.GetFromJsonAsync<JsonElement>($"/api/savings/{goal}/contributions"))
            .EnumerateArray().Single().GetProperty("id").GetInt32();
        var mine = await CsrfClientAsync("user-a");
        await AddIncomeAsync(mine, 100m);
        var own = await CreateGoalAsync(mine, "Mine");

        // A foreign goal and one that does not exist must behave identically.
        foreach (var (g, c) in new[] { (goal, contribution), (99_998, 99_999) })
        {
            var results = new (string Route, HttpResponseMessage Res, HttpStatusCode Expected)[]
            {
                ("GET contributions", await mine.GetAsync($"/api/savings/{g}/contributions"), HttpStatusCode.NotFound),
                ("PUT goal", await mine.PutAsJsonAsync($"/api/savings/{g}", new { name = "Hacked", target = 1m }), HttpStatusCode.NotFound),
                ("POST adjust", await Adjust(mine, g, 10m), HttpStatusCode.BadRequest),
                ("PUT contribution", await mine.PutAsJsonAsync($"/api/savings/contributions/{c}",
                    new { amount = 999m, date = "2026-11-12", isWithdrawal = false, note = "x" }), HttpStatusCode.BadRequest),
                ("POST reconcile", await mine.PostAsJsonAsync($"/api/savings/{g}/reconcile", new { actualBalance = 1m, date = "2026-11-12" }), HttpStatusCode.BadRequest),
                ("POST archive", await mine.PostAsync($"/api/savings/{g}/archive", null), HttpStatusCode.NotFound),
                ("POST restore", await mine.PostAsync($"/api/savings/{g}/restore", null), HttpStatusCode.NotFound),
                ("DELETE", await mine.DeleteAsync($"/api/savings/{g}"), HttpStatusCode.NotFound),
                ("POST transfer from", await mine.PostAsJsonAsync("/api/savings/transfer", Transfer("Savings", g, own, 1m)), HttpStatusCode.BadRequest),
                ("POST transfer to", await mine.PostAsJsonAsync("/api/savings/transfer", Transfer("Checking", 0, g, 1m)), HttpStatusCode.BadRequest),
            };
            foreach (var (route, res, expected) in results)
                res.StatusCode.Should().Be(expected, route);
        }

        var theirs = await GoalAsync(owner, goal);
        theirs.GetProperty("name").GetString().Should().Be("Theirs");
        theirs.GetProperty("balanceMinor").GetInt64().Should().Be(5_000);
        theirs.GetProperty("targetMinor").GetInt64().Should().Be(10_000);
        theirs.GetProperty("isArchived").GetBoolean().Should().BeFalse();
        await using var db = await DbAsync();
        (await db.SavingsContributions.CountAsync()).Should().Be(1);
        (await db.SavingsAccounts.CountAsync()).Should().Be(2);
        (await db.Transactions.CountAsync(t => t.UserId == "user-a" && t.Type == TransactionType.Transfer)).Should().Be(0);
    }

    [Fact]
    public async Task Foreign_archived_goal_cannot_be_deleted_by_someone_else()
    {
        var owner = await CsrfClientAsync("user-b");
        var goal = await CreateGoalAsync(owner, "Theirs");
        await owner.PostAsync($"/api/savings/{goal}/archive", null);
        var mine = await CsrfClientAsync("user-a");

        (await mine.DeleteAsync($"/api/savings/{goal}")).StatusCode.Should().Be(HttpStatusCode.NotFound);

        await using var db = await DbAsync();
        (await db.SavingsAccounts.AnyAsync(g => g.Id == goal)).Should().BeTrue();
    }

    [Fact]
    public async Task Mutations_without_csrf_are_rejected()
    {
        var setup = await CsrfClientAsync("user-a");
        await AddIncomeAsync(setup, 100m);
        var id = await CreateGoalAsync(setup, "Trip", 100m);
        var other = await CreateGoalAsync(setup, "Other");
        await Adjust(setup, id, 10m);
        var contribution = (await setup.GetFromJsonAsync<JsonElement>($"/api/savings/{id}/contributions"))
            .EnumerateArray().Single().GetProperty("id").GetInt32();
        var client = await _host.CreateClientAsync("user-a");
        await _host.GetCsrfTokenAsync(client); // cookie only, no header

        (await client.GetAsync("/api/savings")).StatusCode.Should().Be(HttpStatusCode.OK);
        var attempts = new[]
        {
            await client.PostAsJsonAsync("/api/savings", new { name = "New", target = (decimal?)null }),
            await client.PutAsJsonAsync($"/api/savings/{id}", new { name = "Renamed", target = 5m }),
            await Adjust(client, id, 10m),
            await client.PutAsJsonAsync($"/api/savings/contributions/{contribution}",
                new { amount = 99m, date = "2026-11-12", isWithdrawal = false, note = (string?)null }),
            await client.PostAsJsonAsync($"/api/savings/{id}/reconcile", new { actualBalance = 99m, date = "2026-11-12" }),
            await client.PostAsync($"/api/savings/{id}/archive", null),
            await client.PostAsync($"/api/savings/{id}/restore", null),
            await client.DeleteAsync($"/api/savings/{id}"),
            await client.PostAsJsonAsync("/api/savings/transfer", Transfer("Savings", other, id, 1m)),
        };

        attempts.Should().AllSatisfy(r => r.StatusCode.Should().Be(HttpStatusCode.BadRequest));
        var state = await StateAsync(setup);
        state.GetProperty("accounts").GetArrayLength().Should().Be(2);
        state.GetProperty("archived").GetArrayLength().Should().Be(0);
        var goal = await GoalAsync(setup, id);
        goal.GetProperty("name").GetString().Should().Be("Trip");
        goal.GetProperty("balanceMinor").GetInt64().Should().Be(1_000);
        await using var db = await DbAsync();
        (await db.SavingsContributions.CountAsync()).Should().Be(1);
    }

    [Fact]
    public async Task Unauthenticated_requests_are_401()
    {
        var client = await _host.CreateClientAsync(null);

        (await client.GetAsync("/api/savings")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await client.GetAsync("/api/savings/1/contributions")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Integer_source_kind_is_400_and_changes_nothing()
    {
        var client = await CsrfClientAsync("user-a");
        var id = await CreateGoalAsync(client, "Trip");
        var json = $$"""{"sourceKind":0,"fromAccountId":0,"toAccountId":{{id}},"amount":5}""";

        var res = await client.PostAsync("/api/savings/transfer", new StringContent(json, Encoding.UTF8, "application/json"));

        res.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await BalanceAsync(client, id)).Should().Be(0);
    }

    // The 409 mapping: a writer whose goal balance changed between its read and its save gets
    // "That balance just changed. Please try again." and nothing is saved. Covers every goal writer.
    [Theory]
    [InlineData("adjust")]
    [InlineData("edit-contribution")]
    [InlineData("reconcile")]
    [InlineData("transfer-goal")]
    [InlineData("transfer-checking")]
    [InlineData("rename")]
    [InlineData("archive")]
    [InlineData("restore")]
    [InlineData("delete")]
    public async Task Writer_when_the_balance_changed_underneath_is_409_and_saves_nothing(string writer)
    {
        var rival = new BumpAnyGoalBalanceBeforeSave();
        using var host = new ApiTestHost(createSchema: true, configureServices: s =>
        {
            s.AddSingleton<TimeProvider>(new FixedTimeProvider(new DateTimeOffset(2026, 11, 15, 12, 0, 0, TimeSpan.Zero)));
            s.AddSingleton<IDbContextFactory<AppDbContext>>(sp =>
                new RivalFactory(sp.GetRequiredService<DbContextOptions<AppDbContext>>(), rival, sp.GetRequiredService<MyBudget.Security.IFieldProtector>()));
        });
        await host.SeedAsync(db => { db.Users.Add(new AppUser { Id = "user-a", UserName = "user-a", NormalizedUserName = "USER-A" }); return Task.CompletedTask; });
        var client = await host.CreateClientAsync("user-a");
        client.DefaultRequestHeaders.Add("X-CSRF-TOKEN", await host.GetCsrfTokenAsync(client));
        await AddIncomeAsync(client, 500m);
        var id = await CreateGoalAsync(client, "Trip");
        var other = await CreateGoalAsync(client, "Other");
        await Adjust(client, id, 100m);
        await Adjust(client, other, 100m);
        var contribution = (await client.GetFromJsonAsync<JsonElement>($"/api/savings/{id}/contributions"))
            .EnumerateArray().Single().GetProperty("id").GetInt32();
        var archived = await CreateGoalAsync(client, "Archived");
        await client.PostAsync($"/api/savings/{archived}/archive", null);
        rival.Armed = true;

        var res = writer switch
        {
            "adjust" => await Adjust(client, id, 10m),
            "edit-contribution" => await client.PutAsJsonAsync($"/api/savings/contributions/{contribution}",
                new { amount = 5m, date = "2026-11-12", isWithdrawal = false, note = (string?)null }),
            "reconcile" => await client.PostAsJsonAsync($"/api/savings/{id}/reconcile", new { actualBalance = 50m, date = "2026-11-12" }),
            "transfer-goal" => await client.PostAsJsonAsync("/api/savings/transfer", Transfer("Savings", id, other, 10m)),
            "transfer-checking" => await client.PostAsJsonAsync("/api/savings/transfer", Transfer("Checking", 0, id, 10m)),
            "rename" => await client.PutAsJsonAsync($"/api/savings/{id}", new { name = "Renamed", target = (decimal?)null }),
            "archive" => await client.PostAsync($"/api/savings/{id}/archive", null),
            "restore" => await client.PostAsync($"/api/savings/{archived}/restore", null),
            "delete" => await client.DeleteAsync($"/api/savings/{archived}"),
            _ => throw new ArgumentOutOfRangeException(nameof(writer)),
        };

        res.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await DetailAsync(res)).Should().Be("That balance just changed. Please try again.");
        rival.Armed = false;
        // The rival's write stands (balance 777 on every goal); the losing writer changed nothing else.
        var tripGoal = await GoalAsync(client, id);
        tripGoal.GetProperty("name").GetString().Should().Be("Trip");
        tripGoal.GetProperty("isArchived").GetBoolean().Should().BeFalse();
        (await GoalAsync(client, archived)).GetProperty("isArchived").GetBoolean().Should().BeTrue();
        await using var db = await host.Services.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync();
        var contributionRows = await db.SavingsContributions.CountAsync();
        contributionRows.Should().Be(2, "only the two setup deposits");
        (await db.Transactions.CountAsync(t => t.Type == TransactionType.Transfer)).Should().Be(2);
    }

    private sealed class RivalFactory(DbContextOptions<AppDbContext> options, IInterceptor interceptor, MyBudget.Security.IFieldProtector protector) : IDbContextFactory<AppDbContext>
    {
        public AppDbContext CreateDbContext() =>
            new(new DbContextOptionsBuilder<AppDbContext>(options).AddInterceptors(interceptor).Options, protector);
    }

    private sealed class BumpAnyGoalBalanceBeforeSave : SaveChangesInterceptor
    {
        public bool Armed { get; set; }

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken ct = default)
        {
            if (Armed)
            {
                Armed = false;
                // Autocommits on the context's connection before SaveChanges opens its own transaction.
                await eventData.Context!.Database.ExecuteSqlRawAsync("UPDATE SavingsAccounts SET CurrentBalanceMinor = 777", ct);
            }
            return result;
        }

    }

    // ----- shared goals (family members) -----

    private async Task ShareGoalAsync(int goal, string member, MyBudget.Features.Sharing.Domain.SavingsAccountRole role) =>
        await _host.SeedAsync(db =>
        {
            db.SavingsAccountMembers.Add(new MyBudget.Features.Sharing.Domain.SavingsAccountMember
            {
                SavingsAccountId = goal, UserId = member, Role = role, GrantedAt = DateTimeOffset.UnixEpoch,
            });
            return Task.CompletedTask;
        });

    private async Task UnshareGoalAsync(int goal) =>
        await _host.SeedAsync(db =>
        {
            db.SavingsAccountMembers.RemoveRange(db.SavingsAccountMembers.Where(m => m.SavingsAccountId == goal));
            return Task.CompletedTask;
        });

    [Fact]
    public async Task A_shared_goal_is_listed_for_the_member_as_not_owned_and_offered_as_a_destination_when_Editor()
    {
        var owner = await CsrfClientAsync("sh-owner");
        await _host.SeedAsync(db => { db.Users.Single(u => u.Id == "sh-owner").DisplayName = "Pat"; return Task.CompletedTask; });
        var goal = await CreateGoalAsync(owner, "Joint trip", 500m);
        await Adjust(owner, goal, 40m);
        var viewerGoal = await CreateGoalAsync(owner, "Read only");
        var editor = await CsrfClientAsync("sh-editor");
        await ShareGoalAsync(goal, "sh-editor", MyBudget.Features.Sharing.Domain.SavingsAccountRole.Editor);
        await ShareGoalAsync(viewerGoal, "sh-editor", MyBudget.Features.Sharing.Domain.SavingsAccountRole.Viewer);

        var state = await StateAsync(editor);

        var listed = state.GetProperty("accounts").EnumerateArray().ToList();
        listed.Select(g => g.GetProperty("name").GetString()).Should().BeEquivalentTo(["Joint trip", "Read only"]);
        listed.Should().OnlyContain(g => !g.GetProperty("isOwned").GetBoolean());
        state.GetProperty("destinations").EnumerateArray().Should().ContainSingle()
            .Which.Should().Match<JsonElement>(d =>
                d.GetProperty("id").GetInt32() == goal && !d.GetProperty("isOwned").GetBoolean()
                && d.GetProperty("ownerDisplayName").GetString() == "Pat");
        (await GoalAsync(owner, goal)).GetProperty("isOwned").GetBoolean().Should().BeTrue();
    }

    [Fact]
    public async Task A_Viewer_reads_the_goal_but_every_write_is_refused_and_changes_nothing()
    {
        var owner = await CsrfClientAsync("sv-owner");
        var goal = await CreateGoalAsync(owner, "Shared", 100m);
        await Adjust(owner, goal, 50m);
        var contribution = (await owner.GetFromJsonAsync<JsonElement>($"/api/savings/{goal}/contributions"))
            .EnumerateArray().Single().GetProperty("id").GetInt32();
        var viewer = await CsrfClientAsync("sv-viewer");
        await AddIncomeAsync(viewer, 100m);
        var own = await CreateGoalAsync(viewer, "Own");
        await Adjust(viewer, own, 5m);
        await ShareGoalAsync(goal, "sv-viewer", MyBudget.Features.Sharing.Domain.SavingsAccountRole.Viewer);

        (await viewer.GetAsync($"/api/savings/{goal}/contributions")).StatusCode.Should().Be(HttpStatusCode.OK);
        var results = new (string Route, HttpResponseMessage Res, HttpStatusCode Expected)[]
        {
            ("POST adjust", await Adjust(viewer, goal, 10m), HttpStatusCode.BadRequest),
            ("PUT contribution", await viewer.PutAsJsonAsync($"/api/savings/contributions/{contribution}",
                new { amount = 999m, date = "2026-11-12", isWithdrawal = false, note = "x" }), HttpStatusCode.BadRequest),
            ("POST reconcile", await viewer.PostAsJsonAsync($"/api/savings/{goal}/reconcile", new { actualBalance = 1m, date = "2026-11-12" }), HttpStatusCode.BadRequest),
            ("transfer into", await viewer.PostAsJsonAsync("/api/savings/transfer", Transfer("Savings", own, goal, 1m)), HttpStatusCode.BadRequest),
            ("transfer from Checking into", await viewer.PostAsJsonAsync("/api/savings/transfer", Transfer("Checking", 0, goal, 1m)), HttpStatusCode.BadRequest),
            ("PUT goal", await viewer.PutAsJsonAsync($"/api/savings/{goal}", new { name = "Hacked", target = 1m }), HttpStatusCode.NotFound),
            ("POST archive", await viewer.PostAsync($"/api/savings/{goal}/archive", null), HttpStatusCode.NotFound),
            ("DELETE", await viewer.DeleteAsync($"/api/savings/{goal}"), HttpStatusCode.NotFound),
        };
        foreach (var (route, res, expected) in results)
            res.StatusCode.Should().Be(expected, route);

        (await BalanceAsync(owner, goal)).Should().Be(5_000);
        await AssertBalanceEqualsContributionSumAsync(goal);
        await using var db = await DbAsync();
        (await db.SavingsContributions.CountAsync(c => c.SavingsAccountId == goal)).Should().Be(1);
        (await db.Transactions.CountAsync(t => t.UserId == "sv-viewer" && t.Type == TransactionType.Transfer))
            .Should().Be(1, "only the deposit into their own goal; the refused writes leave no mirror row");
    }

    [Fact]
    public async Task An_Editor_adjusts_edits_reconciles_and_transfers_into_a_shared_goal()
    {
        var owner = await CsrfClientAsync("se-owner");
        var goal = await CreateGoalAsync(owner, "Shared", 1_000m);
        await Adjust(owner, goal, 100m);
        var editor = await CsrfClientAsync("se-editor");
        await AddIncomeAsync(editor, 500m);
        var own = await CreateGoalAsync(editor, "Own");
        await Adjust(editor, own, 80m);
        await ShareGoalAsync(goal, "se-editor", MyBudget.Features.Sharing.Domain.SavingsAccountRole.Editor);

        (await Adjust(editor, goal, 25m)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await Adjust(editor, goal, 5m, withdrawal: true)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await editor.PostAsJsonAsync("/api/savings/transfer", Transfer("Savings", own, goal, 30m))).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await editor.PostAsJsonAsync("/api/savings/transfer", Transfer("Checking", 0, goal, 70m))).StatusCode.Should().Be(HttpStatusCode.NoContent);
        var mine = (await editor.GetFromJsonAsync<JsonElement>($"/api/savings/{goal}/contributions"))
            .EnumerateArray().Single(c => c.GetProperty("note").GetString() is null && c.GetProperty("amountMinor").GetInt64() == 2_500)
            .GetProperty("id").GetInt32();
        (await editor.PutAsJsonAsync($"/api/savings/contributions/{mine}",
            new { amount = 20m, date = "2026-11-12", isWithdrawal = false, note = "fixed" })).StatusCode.Should().Be(HttpStatusCode.NoContent);

        // 100 + 25 - 5 + 30 + 70, then the 25 edited to 20 = 215.
        (await BalanceAsync(editor, goal)).Should().Be(21_500);
        (await BalanceAsync(owner, goal)).Should().Be(21_500);
        await AssertBalanceEqualsContributionSumAsync(goal);

        (await editor.PostAsJsonAsync($"/api/savings/{goal}/reconcile", new { actualBalance = 200m, date = "2026-11-12" }))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await BalanceAsync(owner, goal)).Should().Be(20_000);
        await AssertBalanceEqualsContributionSumAsync(goal);
        // The Editor's Checking paid for the transfer; the owner's did not move.
        (await StateAsync(editor)).GetProperty("checkingMinor").GetInt64().Should().Be(50_000 - 7_000);
        (await StateAsync(owner)).GetProperty("checkingMinor").GetInt64().Should().Be(0);
    }

    [Fact]
    public async Task A_member_revoked_mid_session_gets_404_on_the_next_read_and_the_next_write_is_refused()
    {
        var owner = await CsrfClientAsync("sr-owner");
        var goal = await CreateGoalAsync(owner, "Shared", 100m);
        var member = await CsrfClientAsync("sr-member");
        await ShareGoalAsync(goal, "sr-member", MyBudget.Features.Sharing.Domain.SavingsAccountRole.Editor);
        (await Adjust(member, goal, 10m)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await member.GetAsync($"/api/savings/{goal}/contributions")).StatusCode.Should().Be(HttpStatusCode.OK);

        await UnshareGoalAsync(goal);

        (await member.GetAsync($"/api/savings/{goal}/contributions")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await Adjust(member, goal, 10m)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await StateAsync(member)).GetProperty("accounts").GetArrayLength().Should().Be(0);
        (await BalanceAsync(owner, goal)).Should().Be(1_000);
    }

    [Fact]
    public async Task A_stranger_gets_404_on_a_shared_goals_history_and_the_goal_is_not_in_their_state()
    {
        var owner = await CsrfClientAsync("ss-owner");
        var goal = await CreateGoalAsync(owner, "Shared", 100m);
        var member = await CsrfClientAsync("ss-member");
        await ShareGoalAsync(goal, "ss-member", MyBudget.Features.Sharing.Domain.SavingsAccountRole.Editor);
        var stranger = await CsrfClientAsync("ss-stranger");

        (await stranger.GetAsync($"/api/savings/{goal}/contributions")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await Adjust(stranger, goal, 5m)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await StateAsync(stranger)).GetProperty("accounts").GetArrayLength().Should().Be(0);
        (await member.GetAsync($"/api/savings/{goal}/contributions")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task An_Editor_cannot_adjust_an_archived_shared_goal_but_sees_it_in_the_archived_list()
    {
        var owner = await CsrfClientAsync("sa-owner");
        var goal = await CreateGoalAsync(owner, "Shared", 100m);
        var member = await CsrfClientAsync("sa-member");
        await ShareGoalAsync(goal, "sa-member", MyBudget.Features.Sharing.Domain.SavingsAccountRole.Editor);
        (await owner.PostAsync($"/api/savings/{goal}/archive", null)).StatusCode.Should().Be(HttpStatusCode.NoContent);

        var res = await Adjust(member, goal, 10m);

        res.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await DetailAsync(res)).Should().Contain("archived");
        var state = await StateAsync(member);
        state.GetProperty("accounts").GetArrayLength().Should().Be(0);
        state.GetProperty("archived").EnumerateArray().Should().ContainSingle(g => g.GetProperty("id").GetInt32() == goal);
        (await BalanceAsync(owner, goal)).Should().Be(0);
    }

    [Fact]
    public async Task A_goal_granted_through_the_family_endpoint_is_visible_to_the_member()
    {
        var owner = await CsrfClientAsync("sf-owner");
        var member = await CsrfClientAsync("sf-member");
        await _host.SeedAsync(db =>
        {
            db.BudgetShares.Add(new MyBudget.Features.Sharing.Domain.BudgetShare
            {
                OwnerUserId = "sf-owner", MemberUserId = "sf-member",
                Role = MyBudget.Features.Sharing.Domain.BudgetRole.Viewer, GrantedAt = DateTimeOffset.UnixEpoch,
            });
            return Task.CompletedTask;
        });
        var goal = await CreateGoalAsync(owner, "Granted", 100m);

        (await owner.PostAsJsonAsync("/api/family/savings-grant", new { savingsAccountId = goal, memberUserId = "sf-member", role = "Editor" }))
            .StatusCode.Should().Be(HttpStatusCode.OK);
        (await Adjust(member, goal, 10m)).StatusCode.Should().Be(HttpStatusCode.NoContent);

        (await owner.PostAsJsonAsync("/api/family/savings-revoke", new { savingsAccountId = goal, memberUserId = "sf-member" }))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await member.GetAsync($"/api/savings/{goal}/contributions")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }
}
