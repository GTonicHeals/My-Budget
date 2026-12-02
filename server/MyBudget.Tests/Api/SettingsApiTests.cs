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
public sealed class SettingsApiTests : IDisposable
{
    private ApiTestHost _host;

    public SettingsApiTests() => _host = new ApiTestHost(createSchema: true);

    public void Dispose() => _host.Dispose();

    private async Task<HttpClient> ClientAsync(string userId, string? email = null, string? displayName = null)
    {
        await _host.SeedAsync(db =>
        {
            db.Users.Add(new AppUser
            {
                Id = userId, UserName = userId, NormalizedUserName = userId.ToUpperInvariant(),
                Email = email, DisplayName = displayName,
            });
            return Task.CompletedTask;
        });
        var client = await _host.CreateClientAsync(userId);
        client.DefaultRequestHeaders.Add("X-CSRF-TOKEN", await _host.GetCsrfTokenAsync(client));
        return client;
    }

    private static string[] Names(JsonElement e) => e.EnumerateObject().Select(p => p.Name).ToArray();

    [Fact]
    public async Task Settings_json_matches_contract()
    {
        var client = await ClientAsync("user-a", "ash@example.test", "Ash");

        var s = await client.GetFromJsonAsync<JsonElement>("/api/settings");

        Names(s).Should().BeEquivalentTo(
        [
            "displayName", "email", "version", "defaultBudgetOwnerId", "owners", "theme", "autoLockNextMonth",
            "defaultTransactionBudgetOwnerId", "jointBudgets", "joint",
        ]);
        s.GetProperty("displayName").GetString().Should().Be("Ash");
        s.GetProperty("email").GetString().Should().Be("ash@example.test");
        s.GetProperty("version").GetString().Should().NotBeNullOrWhiteSpace();
        s.GetProperty("theme").ValueKind.Should().Be(JsonValueKind.String);
        s.GetProperty("autoLockNextMonth").GetBoolean().Should().BeFalse();
        s.GetProperty("defaultBudgetOwnerId").ValueKind.Should().Be(JsonValueKind.Null);
        s.GetProperty("defaultTransactionBudgetOwnerId").ValueKind.Should().Be(JsonValueKind.Null);
        s.GetProperty("jointBudgets").ValueKind.Should().Be(JsonValueKind.Null);
        s.GetProperty("joint").ValueKind.Should().Be(JsonValueKind.Null);
        var owner = s.GetProperty("owners").EnumerateArray().Should().ContainSingle().Subject;
        Names(owner).Should().BeEquivalentTo(["ownerId", "label", "isSelf", "canEdit"]);
        owner.GetProperty("ownerId").GetString().Should().Be("user-a");
        owner.GetProperty("label").GetString().Should().Be("Ash");
        owner.GetProperty("isSelf").GetBoolean().Should().BeTrue();
        owner.GetProperty("canEdit").GetBoolean().Should().BeTrue();
    }

    [Fact]
    public async Task Theme_round_trips_and_mirrors_the_cookie()
    {
        var client = await ClientAsync("user-a");

        var res = await client.PostAsJsonAsync("/api/settings/theme", new { theme = "BudgetDark" });

        res.StatusCode.Should().Be(HttpStatusCode.NoContent);
        res.Headers.GetValues("Set-Cookie").Should().Contain(c => c.StartsWith("pm-theme=BudgetDark"));
        (await client.GetFromJsonAsync<JsonElement>("/api/settings")).GetProperty("theme").GetString().Should().Be("BudgetDark");
    }

    [Fact]
    public async Task Theme_with_an_unknown_value_is_a_400()
    {
        var client = await ClientAsync("user-a");

        var res = await client.PostAsJsonAsync("/api/settings/theme", new { theme = "Nope" });

        res.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Autolock_toggle_reports_the_lock_and_shows_in_settings()
    {
        var client = await ClientAsync("user-a");

        var res = await client.PostAsJsonAsync("/api/settings/budget-autolock", new { enabled = true });

        res.StatusCode.Should().Be(HttpStatusCode.OK);
        var lockState = await res.Content.ReadFromJsonAsync<JsonElement>();
        Names(lockState).Should().BeEquivalentTo(["year", "month", "monthLabel", "locked", "autoLockEnabled"]);
        lockState.GetProperty("autoLockEnabled").GetBoolean().Should().BeTrue();
        (await client.GetFromJsonAsync<JsonElement>("/api/settings")).GetProperty("autoLockNextMonth").GetBoolean().Should().BeTrue();
    }

    [Theory]
    [InlineData("/api/settings/default-budget-view")]
    [InlineData("/api/settings/default-transaction-budget")]
    public async Task Default_owner_accepts_self_or_null_and_forbids_others(string path)
    {
        var client = await ClientAsync("user-a");

        (await client.PostAsJsonAsync(path, new { ownerId = (string?)null })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await client.PostAsJsonAsync(path, new { ownerId = "user-a" })).StatusCode.Should().Be(HttpStatusCode.NoContent);

        var forbidden = await client.PostAsJsonAsync(path, new { ownerId = "someone-else" });
        forbidden.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await forbidden.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("detail").GetString()
            .Should().Be("You don't have access to that budget.");
    }

    [Theory]
    [InlineData("/api/settings/theme", "{\"theme\":\"BudgetDark\"}")]
    [InlineData("/api/settings/budget-autolock", "{\"enabled\":true}")]
    [InlineData("/api/settings/default-budget-view", "{\"ownerId\":null}")]
    [InlineData("/api/settings/default-transaction-budget", "{\"ownerId\":null}")]
    [InlineData("/api/budget/lock", "{\"lock\":true}")]
    public async Task Mutations_without_csrf_token_are_rejected(string path, string json)
    {
        await _host.SeedAsync(db =>
        {
            db.Users.Add(new AppUser { Id = "user-a", UserName = "user-a", NormalizedUserName = "USER-A" });
            return Task.CompletedTask;
        });
        var client = await _host.CreateClientAsync("user-a");

        var res = await client.PostAsync(path, new StringContent(json, System.Text.Encoding.UTF8, "application/json"));

        res.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Lock_targets_next_utc_month()
    {
        _host.Dispose();
        _host = new ApiTestHost(createSchema: true, configureServices: s =>
            s.AddSingleton<TimeProvider>(new FixedTimeProvider(new DateTimeOffset(2026, 1, 31, 23, 30, 0, TimeSpan.Zero))));
        var client = await ClientAsync("user-a");

        var get = await client.GetFromJsonAsync<JsonElement>("/api/budget/lock");
        get.GetProperty("year").GetInt32().Should().Be(2026);
        get.GetProperty("month").GetInt32().Should().Be(2);
        get.GetProperty("monthLabel").GetString().Should().Be("February 2026");
        get.GetProperty("locked").GetBoolean().Should().BeFalse();

        var post = await client.PostAsJsonAsync("/api/budget/lock", new { @lock = true });
        post.StatusCode.Should().Be(HttpStatusCode.OK);
        var locked = await post.Content.ReadFromJsonAsync<JsonElement>();
        locked.GetProperty("month").GetInt32().Should().Be(2);
        locked.GetProperty("locked").GetBoolean().Should().BeTrue();
    }

    [Fact]
    public async Task Lock_has_no_side_effects_beyond_the_lock_marker()
    {
        var time = new FixedTimeProvider(new DateTimeOffset(2026, 6, 15, 12, 0, 0, TimeSpan.Zero));
        _host.Dispose();
        _host = new ApiTestHost(createSchema: true, configureServices: s => s.AddSingleton<TimeProvider>(time));
        var client = await ClientAsync("user-a");

        async Task<Dictionary<string, int>> CountsAsync()
        {
            var factory = _host.Services.GetRequiredService<IDbContextFactory<AppDbContext>>();
            await using var db = await factory.CreateDbContextAsync();
            var counts = new Dictionary<string, int>();
            foreach (var et in db.Model.GetEntityTypes().Where(e => e.GetTableName() is not null && e.ClrType != typeof(Dictionary<string, object>)))
            {
                var table = et.GetTableName()!;
                if (counts.ContainsKey(table)) continue;
                var conn = db.Database.GetDbConnection();
                await conn.OpenAsync();
                await using var cmd = conn.CreateCommand();
                cmd.CommandText = $"SELECT COUNT(*) FROM \"{table}\"";
                counts[table] = Convert.ToInt32(await cmd.ExecuteScalarAsync());
                await conn.CloseAsync();
            }
            return counts;
        }

        var before = await CountsAsync();
        (await client.PostAsJsonAsync("/api/budget/lock", new { @lock = true })).EnsureSuccessStatusCode();
        time.Now = new DateTimeOffset(2026, 7, 2, 9, 0, 0, TimeSpan.Zero); // the locked month begins
        (await client.GetAsync("/api/budget/lock")).EnsureSuccessStatusCode();
        var after = await CountsAsync();

        var changed = after.Where(kv => kv.Value != before[kv.Key]).Select(kv => kv.Key).ToList();
        changed.Should().BeEquivalentTo(["BudgetMonthLocks"]);
    }

    [Fact]
    public async Task Root_redirects_to_money()
    {
        var client = await _host.CreateClientAsync(null);

        var res = await client.GetAsync("/");

        res.StatusCode.Should().Be(HttpStatusCode.Redirect);
        res.Headers.Location!.OriginalString.Should().Be("/money/");
    }

    [Theory]
    [InlineData("/app")]
    [InlineData("/app/settings")]
    public async Task Classic_theme_reload_path_redirects_to_money(string path)
    {
        var client = await _host.CreateClientAsync(null);

        var res = await client.GetAsync(path);

        res.StatusCode.Should().Be(HttpStatusCode.Redirect);
        res.Headers.Location!.OriginalString.Should().Be("/money/");
    }

    [Fact]
    public async Task Money_without_a_wwwroot_directory_answers_503_not_a_startup_crash()
    {
        using var host = new ApiTestHost(createWebRoot: false);
        var client = await host.CreateClientAsync("user-a");

        var res = await client.GetAsync("/money/");

        res.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
    }

    [Fact]
    public async Task Money_unauthenticated_redirects_to_login()
    {
        using var host = new ApiTestHost(useTestAuth: false, createSchema: true);
        var client = await host.CreateClientAsync(null);

        var res = await client.GetAsync("/money/");

        res.StatusCode.Should().Be(HttpStatusCode.Redirect);
        res.Headers.Location!.PathAndQuery.Should().StartWith("/Account/Login?ReturnUrl=");
    }
}
