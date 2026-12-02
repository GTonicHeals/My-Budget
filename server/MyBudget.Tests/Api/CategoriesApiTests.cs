using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MyBudget.Data;
using MyBudget.Tests.Infrastructure;

namespace MyBudget.Tests.Api;

[Collection(ApiHostCollection.Name)]
public sealed class CategoriesApiTests : IDisposable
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

    [Fact]
    public async Task First_get_seeds_ten_default_categories()
    {
        await SeedUsersAsync("user-a");
        var client = await _host.CreateClientAsync("user-a");

        (await client.GetAsync("/api/categories")).StatusCode.Should().Be(HttpStatusCode.OK);
        var all = await client.GetFromJsonAsync<JsonElement>("/api/categories/all");

        var names = all.EnumerateArray().Select(c => c.GetProperty("name").GetString()).ToList();
        names.Should().BeEquivalentTo(
            ["Salary", "Other Income", "Groceries", "Housing", "Utilities", "Transport", "Dining", "Health", "Entertainment", "Other"]);
        names.Should().HaveCount(10);
        all.EnumerateArray().Single(c => c.GetProperty("name").GetString() == "Groceries")
            .GetProperty("showWeekly").GetBoolean().Should().BeTrue();
    }

    [Fact]
    public async Task Category_json_matches_contract()
    {
        await SeedUsersAsync("user-a");
        var client = await _host.CreateClientAsync("user-a");

        var list = await client.GetFromJsonAsync<JsonElement>("/api/categories");
        var first = list.EnumerateArray().First();

        first.EnumerateObject().Select(p => p.Name).Should().BeEquivalentTo(["id", "name", "kind", "group", "colorHex", "icon"]);
        first.GetProperty("kind").ValueKind.Should().Be(JsonValueKind.String);
        first.GetProperty("group").ValueKind.Should().Be(JsonValueKind.String);

        var all = await client.GetFromJsonAsync<JsonElement>("/api/categories/all");
        all.EnumerateArray().First().EnumerateObject().Select(p => p.Name)
            .Should().BeEquivalentTo(["id", "name", "kind", "group", "colorHex", "icon", "isArchived", "showWeekly"]);
    }

    [Fact]
    public async Task Other_owner_is_forbidden()
    {
        await SeedUsersAsync("user-a");
        var client = await _host.CreateClientAsync("user-a");

        var res = await client.GetAsync("/api/categories?ownerId=someone-else");

        res.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Create_without_csrf_is_rejected()
    {
        await SeedUsersAsync("user-a");
        var client = await _host.CreateClientAsync("user-a");
        await _host.GetCsrfTokenAsync(client); // cookie only, no header

        var res = await client.PostAsJsonAsync("/api/categories",
            new { name = "Pets", kind = "Expense", group = "Lifestyle", colorHex = "#112233", showWeekly = false });

        res.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Create_then_update_archive_restore_group_weekly_round_trip()
    {
        await SeedUsersAsync("user-a");
        var client = await CsrfClientAsync("user-a");

        var created = await client.PostAsJsonAsync("/api/categories",
            new { name = "Pets", kind = "Expense", group = "Lifestyle", colorHex = "#112233", showWeekly = true });
        created.StatusCode.Should().Be(HttpStatusCode.OK);
        var body = await created.Content.ReadFromJsonAsync<JsonElement>();
        var id = body.GetProperty("id").GetInt32();
        body.GetProperty("group").GetString().Should().Be("Lifestyle");
        body.GetProperty("showWeekly").GetBoolean().Should().BeTrue();

        (await client.PutAsJsonAsync($"/api/categories/{id}", new { name = "Pet care", colorHex = "#445566", showWeekly = false }))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await client.PostAsJsonAsync($"/api/categories/{id}/group", new { group = "Goals" })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await client.PostAsJsonAsync($"/api/categories/{id}/weekly", new { showWeekly = true })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await client.PostAsync($"/api/categories/{id}/archive", null)).StatusCode.Should().Be(HttpStatusCode.NoContent);

        var all = await client.GetFromJsonAsync<JsonElement>("/api/categories/all");
        var row = all.EnumerateArray().Single(c => c.GetProperty("id").GetInt32() == id);
        row.GetProperty("name").GetString().Should().Be("Pet care");
        row.GetProperty("group").GetString().Should().Be("Goals");
        row.GetProperty("showWeekly").GetBoolean().Should().BeTrue();
        row.GetProperty("isArchived").GetBoolean().Should().BeTrue();

        (await client.PostAsync($"/api/categories/{id}/restore", null)).StatusCode.Should().Be(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task Duplicate_name_is_a_400_with_detail()
    {
        await SeedUsersAsync("user-a");
        var client = await CsrfClientAsync("user-a");
        await client.GetAsync("/api/categories"); // seeds defaults

        var res = await client.PostAsJsonAsync("/api/categories",
            new { name = "groceries", kind = "Expense", group = "Essentials", colorHex = "#112233", showWeekly = false });

        res.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("detail").GetString().Should().Contain("already have");
    }

    [Fact]
    public async Task Cannot_touch_another_users_category()
    {
        await SeedUsersAsync("user-a", "user-b");
        var a = await CsrfClientAsync("user-a");
        var created = await a.PostAsJsonAsync("/api/categories",
            new { name = "Private", kind = "Expense", group = "Essentials", colorHex = "#112233", showWeekly = false });
        var id = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();

        var b = await CsrfClientAsync("user-b");
        var responses = new[]
        {
            await b.PostAsync($"/api/categories/{id}/archive", null),
            await b.PostAsync($"/api/categories/{id}/restore", null),
            await b.PostAsJsonAsync($"/api/categories/{id}/group", new { group = "Goals" }),
            await b.PostAsJsonAsync($"/api/categories/{id}/weekly", new { showWeekly = true }),
            await b.PutAsJsonAsync($"/api/categories/{id}", new { name = "Hijacked", colorHex = "#000000", showWeekly = true }),
        };

        foreach (var res in responses)
            ((int)res.StatusCode).Should().BeOneOf(400, 404);

        await using var db = await _host.Services.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync();
        var row = await db.Categories.SingleAsync(c => c.Id == id);
        row.Name.Should().Be("Private");
        row.UserId.Should().Be("user-a");
        row.IsArchived.Should().BeFalse();
        row.ShowWeekly.Should().BeFalse();
        row.Group.ToString().Should().Be("Essentials");
    }
}
