using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MyBudget.Data;
using MyBudget.Features.Budgeting.Domain;
using MyBudget.Tests.Infrastructure;

namespace MyBudget.Tests.Api;

[Collection(ApiHostCollection.Name)]
public sealed class BudgetApiTests : IDisposable
{
    private readonly ApiTestHost _host = new(createSchema: true);

    public void Dispose() => _host.Dispose();

    private async Task<HttpClient> CsrfClientAsync(string userId)
    {
        await _host.SeedAsync(db =>
        {
            db.Users.Add(new AppUser { Id = userId, UserName = userId, NormalizedUserName = userId.ToUpperInvariant() });
            return Task.CompletedTask;
        });
        var client = await _host.CreateClientAsync(userId);
        client.DefaultRequestHeaders.Add("X-CSRF-TOKEN", await _host.GetCsrfTokenAsync(client));
        return client;
    }

    private static async Task<int> CategoryIdAsync(HttpClient client, string name)
    {
        var list = await client.GetFromJsonAsync<JsonElement>("/api/categories");
        return list.EnumerateArray().Single(c => c.GetProperty("name").GetString() == name).GetProperty("id").GetInt32();
    }

    private static string[] Names(JsonElement e) => e.EnumerateObject().Select(p => p.Name).ToArray();

    private static readonly string[] MonthFields =
    [
        "year", "month", "incomeMinor", "upcomingIncomeMinor", "groups", "budgetedMinor", "spentMinor",
        "unbudgetedSpentMinor", "leftToSpendMinor", "netMinor", "isFullyBudgeted", "noneOver",
    ];

    [Fact]
    public async Task Month_json_matches_contract()
    {
        var client = await CsrfClientAsync("user-a");
        var groceries = await CategoryIdAsync(client, "Groceries");
        await client.PostAsJsonAsync("/api/transactions", new { amount = 20, categoryId = groceries, date = "2026-11-10" });
        await client.PostAsJsonAsync("/api/budget/cap", new { categoryId = groceries, year = 2026, month = 11, limit = 100, enableCarryOver = false, ownerId = (string?)null });

        var month = await client.GetFromJsonAsync<JsonElement>("/api/budget/month?year=2026&month=11");

        Names(month).Should().BeEquivalentTo(MonthFields);
        var group = month.GetProperty("groups").EnumerateArray().First();
        Names(group).Should().BeEquivalentTo(["group", "categories", "budgetMinor", "spentMinor"]);
        group.GetProperty("group").ValueKind.Should().Be(JsonValueKind.String);
        var row = group.GetProperty("categories").EnumerateArray().Single(r => r.GetProperty("name").GetString() == "Groceries");
        Names(row).Should().BeEquivalentTo(
        [
            "categoryId", "name", "group", "colorHex", "templateMinor", "carryOverEnabled", "carryOverMinor",
            "isFromDefault", "spentMinor", "hasBudget", "budgetMinor", "leftMinor", "status",
        ]);
        row.GetProperty("templateMinor").GetInt64().Should().Be(10000);
        row.GetProperty("spentMinor").GetInt64().Should().Be(2000);
        row.GetProperty("leftMinor").GetInt64().Should().Be(8000);
        row.GetProperty("status").GetString().Should().Be("Good");
        row.GetProperty("hasBudget").GetBoolean().Should().BeTrue();
    }

    [Fact]
    public async Task Report_json_matches_contract()
    {
        var client = await CsrfClientAsync("user-a");
        await CategoryIdAsync(client, "Groceries");

        var report = await client.GetFromJsonAsync<JsonElement>("/api/budget/report?year=2026&month=11");

        Names(report).Should().BeEquivalentTo(["year", "month", "canEdit", "rows"]);
        report.GetProperty("canEdit").GetBoolean().Should().BeTrue();
        var rows = report.GetProperty("rows").EnumerateArray().ToList();
        rows.Should().NotBeEmpty();
        Names(rows[0]).Should().BeEquivalentTo(
        [
            "categoryId", "categoryName", "colorHex", "spentMinor", "templateLimitMinor", "limitMinor",
            "carryOverMinor", "carryOverEnabled", "defaultBudgetMinor", "isFromDefault", "showWeekly",
            "weekSpentMinor", "perWeekMinor", "weekAllowanceMinor", "aheadOfPace", "weekStartLeftMinor",
            "weekStartDaysLeft",
        ]);
        rows.Select(r => r.GetProperty("categoryName").GetString()).Should().NotContain("Salary"); // expense only
    }

    [Theory]
    [InlineData("/api/budget/month?year=2026&month=13")]
    [InlineData("/api/budget/month?year=2026&month=0")]
    [InlineData("/api/budget/report?year=2026&month=13")]
    public async Task Month_out_of_range_is_400(string url)
    {
        var client = await CsrfClientAsync("user-a");

        var res = await client.GetAsync(url);

        res.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("detail").GetString()
            .Should().Be("Month must be 1–12.");
    }

    [Fact]
    public async Task Year_out_of_range_is_400()
    {
        var client = await CsrfClientAsync("user-a");

        (await client.GetAsync("/api/budget/month?year=0&month=1")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await client.GetAsync("/api/budget/report?year=99999&month=1")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Theory]
    [InlineData(-5)]
    [InlineData(12.345)]
    [InlineData(1e15)]
    public async Task Bad_cap_is_400_with_a_message_and_writes_nothing(double limit)
    {
        var client = await CsrfClientAsync("user-a");
        var groceries = await CategoryIdAsync(client, "Groceries");

        var res = await client.PostAsJsonAsync("/api/budget/cap",
            new { categoryId = groceries, year = 2026, month = 11, limit, enableCarryOver = false });

        res.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("detail").GetString().Should().NotBeNullOrWhiteSpace();
        await using var db = await DbAsync();
        (await db.Budgets.AnyAsync()).Should().BeFalse();
    }

    [Theory]
    [InlineData(-5)]
    [InlineData(12.345)]
    public async Task Bad_default_is_400_with_a_message(double amount)
    {
        var client = await CsrfClientAsync("user-a");
        var groceries = await CategoryIdAsync(client, "Groceries");

        var res = await client.PostAsJsonAsync("/api/budget/default",
            new { categoryId = groceries, amount, enableCarryOver = false });

        res.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("detail").GetString().Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public async Task Cap_set_then_cleared_round_trip()
    {
        var client = await CsrfClientAsync("user-a");
        var groceries = await CategoryIdAsync(client, "Groceries");

        (await client.PostAsJsonAsync("/api/budget/cap",
            new { categoryId = groceries, year = 2026, month = 11, limit = 250.5, enableCarryOver = true, ownerId = (string?)null }))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);
        var report = await client.GetFromJsonAsync<JsonElement>("/api/budget/report?year=2026&month=11");
        var row = report.GetProperty("rows").EnumerateArray().Single(r => r.GetProperty("categoryId").GetInt32() == groceries);
        row.GetProperty("templateLimitMinor").GetInt64().Should().Be(25050);
        row.GetProperty("carryOverEnabled").GetBoolean().Should().BeTrue();

        await client.PostAsJsonAsync("/api/budget/cap", new { categoryId = groceries, year = 2026, month = 11, limit = 0, enableCarryOver = false });
        report = await client.GetFromJsonAsync<JsonElement>("/api/budget/report?year=2026&month=11");
        report.GetProperty("rows").EnumerateArray().Single(r => r.GetProperty("categoryId").GetInt32() == groceries)
            .GetProperty("templateLimitMinor").ValueKind.Should().Be(JsonValueKind.Null);
    }

    [Fact]
    public async Task Default_cap_applies_to_month_without_cap()
    {
        var client = await CsrfClientAsync("user-a");
        var groceries = await CategoryIdAsync(client, "Groceries");

        (await client.PostAsJsonAsync("/api/budget/default",
            new { categoryId = groceries, amount = 500.00, enableCarryOver = false, ownerId = (string?)null }))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);

        var month = await client.GetFromJsonAsync<JsonElement>("/api/budget/month?year=2026&month=11");
        var row = month.GetProperty("groups").EnumerateArray()
            .SelectMany(g => g.GetProperty("categories").EnumerateArray())
            .Single(r => r.GetProperty("categoryId").GetInt32() == groceries);
        row.GetProperty("budgetMinor").GetInt64().Should().Be(50000);
        row.GetProperty("isFromDefault").GetBoolean().Should().BeTrue();
    }

    [Fact]
    public async Task Copy_previous_fills_the_month_and_reports_the_count()
    {
        var client = await CsrfClientAsync("user-a");
        var groceries = await CategoryIdAsync(client, "Groceries");
        await client.PostAsJsonAsync("/api/budget/cap", new { categoryId = groceries, year = 2026, month = 10, limit = 300, enableCarryOver = false });

        var res = await client.PostAsJsonAsync("/api/budget/copy-previous", new { year = 2026, month = 11, ownerId = (string?)null });

        res.StatusCode.Should().Be(HttpStatusCode.OK);
        (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("copied").GetInt32().Should().Be(1);
    }

    [Fact]
    public async Task Other_owner_is_403()
    {
        var client = await CsrfClientAsync("user-a");
        var groceries = await CategoryIdAsync(client, "Groceries");

        (await client.GetAsync("/api/budget/month?year=2026&month=11&ownerId=someone-else")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await client.GetAsync("/api/budget/report?year=2026&month=11&ownerId=someone-else")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await client.PostAsJsonAsync("/api/budget/cap",
            new { categoryId = groceries, year = 2026, month = 11, limit = 10, enableCarryOver = false, ownerId = "someone-else" }))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await client.PostAsJsonAsync("/api/budget/default",
            new { categoryId = groceries, amount = 10, enableCarryOver = false, ownerId = "someone-else" }))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await client.PostAsJsonAsync("/api/budget/copy-previous", new { year = 2026, month = 11, ownerId = "someone-else" }))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);

        await using var db = await DbAsync();
        (await db.Budgets.AnyAsync()).Should().BeFalse();
    }

    [Fact]
    public async Task Mutations_without_csrf_are_rejected_but_get_passes()
    {
        await CsrfClientAsync("user-a");
        var client = await _host.CreateClientAsync("user-a");
        await _host.GetCsrfTokenAsync(client); // cookie only, no header

        (await client.GetAsync("/api/budget/month?year=2026&month=11")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await client.PostAsJsonAsync("/api/budget/cap", new { categoryId = 1, year = 2026, month = 11, limit = 5, enableCarryOver = false }))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await client.PostAsJsonAsync("/api/budget/default", new { categoryId = 1, amount = 5, enableCarryOver = false }))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await client.PostAsJsonAsync("/api/budget/copy-previous", new { year = 2026, month = 11 }))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Another_users_category_cap_is_ignored()
    {
        var a = await CsrfClientAsync("user-a");
        var aCat = await CategoryIdAsync(a, "Groceries");
        var b = await CsrfClientAsync("user-b");

        (await b.PostAsJsonAsync("/api/budget/cap", new { categoryId = aCat, year = 2026, month = 11, limit = 99, enableCarryOver = false }))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);

        await using var db = await DbAsync();
        (await db.Budgets.AnyAsync(x => x.CategoryId == aCat)).Should().BeFalse();
    }

    // Today is pinned to 2026-11-15 (UTC) in a dedicated host so the bills window is deterministic.
    private static ApiTestHost UpcomingHost() =>
        new(createSchema: true, configureServices: s =>
            s.AddSingleton<TimeProvider>(new FixedTimeProvider(new DateTimeOffset(2026, 11, 15, 12, 0, 0, TimeSpan.Zero))));

    private static object RecurringBody(int categoryId, string startDate, string? description = null, decimal amount = 30m) => new
    {
        categoryId, amount, frequency = "Monthly", startDate, description,
        savingsAccountId = (int?)null, savingsAllocationAmount = (decimal?)null, savingsAllocationPercentage = (decimal?)null,
        debtId = (int?)null, debtAllocationAmount = (decimal?)null,
    };

    private static async Task<HttpClient> CsrfClientOnAsync(ApiTestHost host, string userId)
    {
        await host.SeedAsync(db =>
        {
            db.Users.Add(new AppUser { Id = userId, UserName = userId, NormalizedUserName = userId.ToUpperInvariant() });
            return Task.CompletedTask;
        });
        var client = await host.CreateClientAsync(userId);
        client.DefaultRequestHeaders.Add("X-CSRF-TOKEN", await host.GetCsrfTokenAsync(client));
        return client;
    }

    [Fact]
    public async Task Upcoming_bills_lists_active_expense_items_in_window_sorted()
    {
        using var host = UpcomingHost();
        var client = await CsrfClientOnAsync(host, "user-a");
        var groceries = await CategoryIdAsync(client, "Groceries");
        var housing = await CategoryIdAsync(client, "Housing");
        var utilities = await CategoryIdAsync(client, "Utilities");
        var salary = await CategoryIdAsync(client, "Salary");
        await client.PostAsJsonAsync("/api/recurring", RecurringBody(housing, "2026-11-30", "Rent", 1200m));
        await client.PostAsJsonAsync("/api/recurring", RecurringBody(groceries, "2026-11-18"));          // no description: named by category
        await client.PostAsJsonAsync("/api/recurring", RecurringBody(salary, "2026-11-17", "Pay"));      // income: absent
        await client.PostAsJsonAsync("/api/recurring", RecurringBody(utilities, "2027-03-01", "Power")); // outside the 45-day window: absent
        await client.PostAsJsonAsync("/api/recurring", RecurringBody(utilities, "2026-11-19", "Water")); // paused below: absent
        var items = await client.GetFromJsonAsync<JsonElement>("/api/recurring");
        var waterId = items.GetProperty("items").EnumerateArray()
            .Single(i => i.GetProperty("description").GetString() == "Water").GetProperty("id").GetInt32();
        await client.PostAsJsonAsync($"/api/recurring/{waterId}/toggle", new { isActive = false });

        var bills = await client.GetFromJsonAsync<JsonElement>("/api/budget/upcoming-bills?days=45");

        var rows = bills.EnumerateArray().ToList();
        rows.Select(r => r.GetProperty("name").GetString()).Should().Equal("Groceries", "Rent");
        rows.Select(r => r.GetProperty("date").GetString()).Should().Equal("2026-11-18", "2026-11-30");
        rows[1].GetProperty("amountMinor").GetInt64().Should().Be(120000);
        rows[1].GetProperty("category").GetString().Should().Be("Housing");
    }

    [Fact]
    public async Task Upcoming_bills_json_matches_contract()
    {
        using var host = UpcomingHost();
        var client = await CsrfClientOnAsync(host, "user-a");
        var housing = await CategoryIdAsync(client, "Housing");
        await client.PostAsJsonAsync("/api/recurring", RecurringBody(housing, "2026-11-20", "Rent"));

        var bills = await client.GetFromJsonAsync<JsonElement>("/api/budget/upcoming-bills?days=45");

        var bill = bills.EnumerateArray().Single();
        Names(bill).Should().BeEquivalentTo(["name", "category", "date", "amountMinor"]);
        bill.GetProperty("date").GetString().Should().Be("2026-11-20");
        bill.GetProperty("amountMinor").ValueKind.Should().Be(JsonValueKind.Number);
    }

    [Fact]
    public async Task Upcoming_bills_days_window_is_respected_and_clamped()
    {
        using var host = UpcomingHost();
        var client = await CsrfClientOnAsync(host, "user-a");
        var housing = await CategoryIdAsync(client, "Housing");
        await client.PostAsJsonAsync("/api/recurring", RecurringBody(housing, "2026-11-25", "Rent"));

        (await client.GetFromJsonAsync<JsonElement>("/api/budget/upcoming-bills?days=5")).GetArrayLength().Should().Be(0);
        (await client.GetFromJsonAsync<JsonElement>("/api/budget/upcoming-bills?days=10")).GetArrayLength().Should().Be(1);
        // No days: the default window includes it; an absurd one is clamped, not an error.
        (await client.GetFromJsonAsync<JsonElement>("/api/budget/upcoming-bills")).GetArrayLength().Should().Be(1);
        (await client.GetAsync("/api/budget/upcoming-bills?days=100000")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await client.GetAsync("/api/budget/upcoming-bills?days=-3")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Unauthenticated_budget_get_is_401()
    {
        var client = await _host.CreateClientAsync(null);

        (await client.GetAsync("/api/budget/month?year=2026&month=11")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    private static readonly string[] CarryHistoryFields = ["months", "hasOlder", "prefill"];
    private static readonly string[] CarryMonthFields = ["year", "month", "budgetMinor", "spentMinor", "leftoverMinor", "hasBudget", "carryOn"];
    private static readonly string[] CarryPrefillFields = ["mode", "start", "keepStart", "rangeFrom", "rangeTo", "picks", "pickFacts", "autoMonths"];

    [Fact]
    public async Task Carry_history_json_matches_contract()
    {
        var client = await CsrfClientAsync("user-a");
        var groceries = await CategoryIdAsync(client, "Groceries");
        await client.PostAsJsonAsync("/api/transactions", new { amount = 30, categoryId = groceries, date = "2026-10-10" });
        await client.PostAsJsonAsync("/api/budget/cap", new { categoryId = groceries, year = 2026, month = 10, limit = 100, enableCarryOver = true, ownerId = (string?)null });
        await client.PostAsJsonAsync("/api/budget/cap", new { categoryId = groceries, year = 2026, month = 11, limit = 100, enableCarryOver = true, ownerId = (string?)null });

        var history = await client.GetFromJsonAsync<JsonElement>(
            $"/api/budget/carry-history?categoryId={groceries}&year=2026&month=11&before=2026-11");

        Names(history).Should().BeEquivalentTo(CarryHistoryFields);
        var month = history.GetProperty("months").EnumerateArray().First();
        Names(month).Should().BeEquivalentTo(CarryMonthFields);
        month.GetProperty("leftoverMinor").GetInt64().Should().Be(7000);
        var prefill = history.GetProperty("prefill");
        Names(prefill).Should().BeEquivalentTo(CarryPrefillFields);
        prefill.GetProperty("mode").ValueKind.Should().Be(JsonValueKind.String);
        Names(prefill.GetProperty("start")).Should().BeEquivalentTo(["year", "month"]);
        var pick = prefill.GetProperty("picks").EnumerateArray().First();
        Names(pick).Should().BeEquivalentTo(["year", "month", "treatment"]);
        pick.GetProperty("treatment").GetString().Should().Be("Count");
    }

    [Fact]
    public async Task Overspend_carries_negative()
    {
        var client = await CsrfClientAsync("user-a");
        var groceries = await CategoryIdAsync(client, "Groceries");
        await client.PostAsJsonAsync("/api/transactions", new { amount = 130, categoryId = groceries, date = "2026-11-10" });
        foreach (var month in new[] { 11, 12 })
            await client.PostAsJsonAsync("/api/budget/cap", new { categoryId = groceries, year = 2026, month, limit = 100, enableCarryOver = true, ownerId = (string?)null });

        var report = await client.GetFromJsonAsync<JsonElement>("/api/budget/report?year=2026&month=12");

        var row = report.GetProperty("rows").EnumerateArray().Single(r => r.GetProperty("categoryId").GetInt32() == groceries);
        row.GetProperty("carryOverMinor").GetInt64().Should().Be(-3000);
    }

    [Fact]
    public async Task Carry_plan_saves_and_turns_carry_over_on()
    {
        var client = await CsrfClientAsync("user-a");
        var groceries = await CategoryIdAsync(client, "Groceries");

        var res = await client.PostAsJsonAsync("/api/budget/carry-plan", new
        {
            categoryId = groceries, year = 2026, month = 11, mode = "Fresh", rangeFrom = (object?)null, rangeTo = (object?)null,
            months = Array.Empty<object>(), limit = 80.25, keepStart = false, ownerId = (string?)null,
        });

        res.StatusCode.Should().Be(HttpStatusCode.NoContent);
        await using var db = await DbAsync();
        var cap = await db.Budgets.SingleAsync(b => b.CategoryId == groceries);
        (cap.LimitMinor, cap.EnableCarryOver).Should().Be((8025L, true));
        (await db.CarryOverPlans.SingleAsync(p => p.CategoryId == groceries)).Mode.Should().Be(CarryOverMode.Fresh);
    }

    [Fact]
    public async Task Carry_plan_other_owner_is_403()
    {
        var client = await CsrfClientAsync("user-a");
        var groceries = await CategoryIdAsync(client, "Groceries");

        (await client.GetAsync($"/api/budget/carry-history?categoryId={groceries}&year=2026&month=11&ownerId=someone-else"))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await client.PostAsJsonAsync("/api/budget/carry-plan", new
        {
            categoryId = groceries, year = 2026, month = 11, mode = "Fresh", months = Array.Empty<object>(),
            limit = 10, keepStart = false, ownerId = "someone-else",
        })).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        await using var db = await DbAsync();
        (await db.CarryOverPlans.AnyAsync()).Should().BeFalse();
    }

    [Fact]
    public async Task Carry_plan_without_csrf_token_is_rejected()
    {
        await CsrfClientAsync("user-a");
        var bare = await _host.CreateClientAsync("user-a");

        var res = await bare.PostAsJsonAsync("/api/budget/carry-plan", new
        {
            categoryId = 1, year = 2026, month = 11, mode = "Fresh", months = Array.Empty<object>(), limit = 10, keepStart = false,
        });

        res.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Carry_plan_rejects_bad_input_and_writes_nothing()
    {
        var client = await CsrfClientAsync("user-a");
        var groceries = await CategoryIdAsync(client, "Groceries");
        var other = await CsrfClientAsync("user-b");
        var foreign = await CategoryIdAsync(other, "Groceries");

        object Body(int cat, decimal limit, int month = 11) => new
        {
            categoryId = cat, year = 2026, month, mode = "Fresh", months = Array.Empty<object>(), limit, keepStart = false,
        };

        foreach (var body in new[] { Body(groceries, 12.345m), Body(groceries, -5m), Body(groceries, 0m), Body(groceries, 10m, 13), Body(foreign, 10m) })
        {
            var res = await client.PostAsJsonAsync("/api/budget/carry-plan", body);
            res.StatusCode.Should().Be(HttpStatusCode.BadRequest);
            (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("detail").GetString().Should().NotBeNullOrWhiteSpace();
        }

        (await client.GetAsync($"/api/budget/carry-history?categoryId={foreign}&year=2026&month=11"))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);
        await using var db = await DbAsync();
        (await db.CarryOverPlans.AnyAsync()).Should().BeFalse();
        (await db.Budgets.AnyAsync()).Should().BeFalse();
    }

    private async Task<AppDbContext> DbAsync() =>
        await ((IDbContextFactory<AppDbContext>)_host.Services.GetService(typeof(IDbContextFactory<AppDbContext>))!).CreateDbContextAsync();
}
