using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MyBudget.Data;
using MyBudget.Tests.Infrastructure;

namespace MyBudget.Tests.Api;

[Collection(ApiHostCollection.Name)]
public sealed class TransactionsApiTests : IDisposable
{
    private readonly ApiTestHost _host = new(createSchema: true);

    public void Dispose() => _host.Dispose();

    private Task SeedUsersAsync(params string[] ids) => _host.SeedAsync(db =>
    {
        foreach (var id in ids)
            db.Users.Add(new AppUser { Id = id, UserName = id, NormalizedUserName = id.ToUpperInvariant() });
        return Task.CompletedTask;
    });

    private async Task<HttpClient> CsrfClientAsync(string userId)
    {
        var client = await _host.CreateClientAsync(userId);
        client.DefaultRequestHeaders.Add("X-CSRF-TOKEN", await _host.GetCsrfTokenAsync(client));
        return client;
    }

    // Categories are seeded on first GET; returns the named category's id.
    private static async Task<int> CategoryIdAsync(HttpClient client, string name)
    {
        var all = await client.GetFromJsonAsync<JsonElement>("/api/categories");
        return all.EnumerateArray().Single(c => c.GetProperty("name").GetString() == name).GetProperty("id").GetInt32();
    }

    [Fact]
    public async Task Page_json_matches_contract()
    {
        await SeedUsersAsync("user-a");
        var client = await CsrfClientAsync("user-a");
        var cat = await CategoryIdAsync(client, "Groceries");
        (await client.PostAsJsonAsync("/api/transactions",
            new { amount = 41.20, categoryId = cat, date = "2026-11-18", description = "Weekly shop", merchant = "FreshCo" }))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        var page = await client.GetFromJsonAsync<JsonElement>("/api/transactions?page=0&pageSize=25&sort=Date&dir=desc");

        page.EnumerateObject().Select(p => p.Name).Should().BeEquivalentTo(["items", "totalItems", "page", "pageSize", "canEdit"]);
        page.GetProperty("totalItems").GetInt32().Should().Be(1);
        page.GetProperty("canEdit").GetBoolean().Should().BeTrue();
        var row = page.GetProperty("items").EnumerateArray().Single();
        row.EnumerateObject().Select(p => p.Name).Should().BeEquivalentTo(
            ["id", "amountMinor", "categoryId", "categoryName", "kind", "date", "description", "merchant", "type", "loggedBy"]);
        row.GetProperty("date").GetString().Should().Be("2026-11-18");
        row.GetProperty("type").GetString().Should().Be("Standard");
        row.GetProperty("kind").GetString().Should().Be("Expense");
        row.GetProperty("categoryName").GetString().Should().Be("Groceries");
        row.GetProperty("amountMinor").GetInt64().Should().Be(4120);
        row.GetProperty("loggedBy").ValueKind.Should().Be(JsonValueKind.Null);
    }

    [Fact]
    public async Task Create_converts_dollars_to_minor_units()
    {
        await SeedUsersAsync("user-a");
        var client = await CsrfClientAsync("user-a");
        var cat = await CategoryIdAsync(client, "Groceries");

        var res = await client.PostAsJsonAsync("/api/transactions",
            new { amount = 12.34, categoryId = cat, date = "2026-11-10", description = (string?)null, merchant = (string?)null });

        res.StatusCode.Should().Be(HttpStatusCode.OK);
        var body = await res.Content.ReadFromJsonAsync<JsonElement>();
        body.GetProperty("amountMinor").GetInt64().Should().Be(1234);
    }

    [Theory]
    [InlineData(12.345)]
    [InlineData(0)]
    [InlineData(-3)]
    [InlineData(1e15)]
    public async Task Create_with_bad_amount_is_400_with_a_message(double amount)
    {
        await SeedUsersAsync("user-a");
        var client = await CsrfClientAsync("user-a");
        var cat = await CategoryIdAsync(client, "Groceries");

        var res = await client.PostAsJsonAsync("/api/transactions",
            new { amount, categoryId = cat, date = "2026-11-10" });

        res.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var body = await res.Content.ReadFromJsonAsync<JsonElement>();
        body.GetProperty("detail").GetString().Should().NotBeNullOrWhiteSpace();
        (await client.GetFromJsonAsync<JsonElement>("/api/transactions")).GetProperty("totalItems").GetInt32().Should().Be(0);
    }

    [Fact]
    public async Task Create_with_other_ownerId_is_403()
    {
        await SeedUsersAsync("user-a");
        var client = await CsrfClientAsync("user-a");
        var cat = await CategoryIdAsync(client, "Groceries");

        var res = await client.PostAsJsonAsync("/api/transactions",
            new { amount = 5, categoryId = cat, date = "2026-11-10", ownerId = "someone-else" });

        res.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Update_delete_and_list_with_other_ownerId_are_403()
    {
        await SeedUsersAsync("user-a");
        var client = await CsrfClientAsync("user-a");
        var cat = await CategoryIdAsync(client, "Groceries");

        (await client.GetAsync("/api/transactions?ownerId=someone-else")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await client.DeleteAsync("/api/transactions/1?ownerId=someone-else")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await client.PutAsJsonAsync("/api/transactions/1",
            new { amount = 5, categoryId = cat, date = "2026-11-10", ownerId = "someone-else" }))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Create_in_another_users_category_is_rejected()
    {
        await SeedUsersAsync("user-a", "user-b");
        var a = await _host.CreateClientAsync("user-a");
        var aCat = await CategoryIdAsync(a, "Groceries");
        var b = await CsrfClientAsync("user-b");

        var res = await b.PostAsJsonAsync("/api/transactions", new { amount = 5, categoryId = aCat, date = "2026-11-10" });

        ((int)res.StatusCode).Should().BeOneOf(400, 404);
        (await b.GetFromJsonAsync<JsonElement>("/api/transactions")).GetProperty("totalItems").GetInt32().Should().Be(0);
    }

    [Fact]
    public async Task Mutations_without_csrf_are_rejected_but_get_passes()
    {
        await SeedUsersAsync("user-a");
        var client = await _host.CreateClientAsync("user-a");
        await _host.GetCsrfTokenAsync(client); // cookie only, no header
        var cat = await CategoryIdAsync(client, "Groceries");

        (await client.GetAsync("/api/transactions")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await client.PostAsJsonAsync("/api/transactions", new { amount = 5, categoryId = cat, date = "2026-11-10" }))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await client.PutAsJsonAsync("/api/transactions/1", new { amount = 5, categoryId = cat, date = "2026-11-10" }))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await client.DeleteAsync("/api/transactions/1")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Update_then_delete_round_trip_and_foreign_row_is_404()
    {
        await SeedUsersAsync("user-a", "user-b");
        var a = await CsrfClientAsync("user-a");
        var cat = await CategoryIdAsync(a, "Groceries");
        var created = await (await a.PostAsJsonAsync("/api/transactions",
            new { amount = 10, categoryId = cat, date = "2026-11-10" })).Content.ReadFromJsonAsync<JsonElement>();
        var id = created.GetProperty("id").GetInt32();

        (await a.PutAsJsonAsync($"/api/transactions/{id}",
            new { amount = 20.5, categoryId = cat, date = "2026-11-11", description = "Edited" }))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);
        var row = (await a.GetFromJsonAsync<JsonElement>("/api/transactions")).GetProperty("items").EnumerateArray().Single();
        row.GetProperty("amountMinor").GetInt64().Should().Be(2050);
        row.GetProperty("description").GetString().Should().Be("Edited");

        var b = await CsrfClientAsync("user-b");
        var bCat = await CategoryIdAsync(b, "Groceries");
        (await b.DeleteAsync($"/api/transactions/{id}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await b.PutAsJsonAsync($"/api/transactions/{id}", new { amount = 1, categoryId = bCat, date = "2026-11-11" }))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);

        (await a.DeleteAsync($"/api/transactions/{id}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await a.GetFromJsonAsync<JsonElement>("/api/transactions")).GetProperty("totalItems").GetInt32().Should().Be(0);
    }

    [Fact]
    public async Task List_honours_search_kind_sort_and_paging_parameters()
    {
        await SeedUsersAsync("user-a");
        var client = await CsrfClientAsync("user-a");
        var groceries = await CategoryIdAsync(client, "Groceries");
        var salary = await CategoryIdAsync(client, "Salary");
        foreach (var (amt, cat, d, desc) in new[] { (5, groceries, "2026-11-01", "Apples"), (9, groceries, "2026-11-02", "Bread"), (1000, salary, "2026-11-03", "Pay") })
            await client.PostAsJsonAsync("/api/transactions", new { amount = amt, categoryId = cat, date = d, description = desc });

        var sorted = await client.GetFromJsonAsync<JsonElement>("/api/transactions?page=0&pageSize=2&sort=Amount&dir=asc&kind=Expense");
        sorted.GetProperty("totalItems").GetInt32().Should().Be(2);
        sorted.GetProperty("items").EnumerateArray().Select(r => r.GetProperty("description").GetString())
            .Should().Equal("Apples", "Bread");

        var searched = await client.GetFromJsonAsync<JsonElement>(
            $"/api/transactions?search=brea&categoryId={groceries}&dateFrom=2026-11-01&dateTo=2026-11-30");
        searched.GetProperty("items").EnumerateArray().Single().GetProperty("description").GetString().Should().Be("Bread");
    }
}
