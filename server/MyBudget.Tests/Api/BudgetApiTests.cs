using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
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

    [Fact]
    public async Task Upcoming_bills_is_empty_array()
    {
        var client = await CsrfClientAsync("user-a");

        var bills = await client.GetFromJsonAsync<JsonElement>("/api/budget/upcoming-bills?days=45");

        bills.ValueKind.Should().Be(JsonValueKind.Array);
        bills.GetArrayLength().Should().Be(0);
    }

    [Fact]
    public async Task Unauthenticated_budget_get_is_401()
    {
        var client = await _host.CreateClientAsync(null);

        (await client.GetAsync("/api/budget/month?year=2026&month=11")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    private async Task<AppDbContext> DbAsync() =>
        await ((IDbContextFactory<AppDbContext>)_host.Services.GetService(typeof(IDbContextFactory<AppDbContext>))!).CreateDbContextAsync();
}
