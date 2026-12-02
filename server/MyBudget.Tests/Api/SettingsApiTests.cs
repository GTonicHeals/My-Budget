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
        s.GetProperty("jointBudgets").GetArrayLength().Should().Be(0);
        s.GetProperty("joint").ValueKind.Should().Be(JsonValueKind.Null);
        var owner = s.GetProperty("owners").EnumerateArray().Should().ContainSingle().Subject;
        Names(owner).Should().BeEquivalentTo(["ownerId", "label", "isSelf", "canEdit"]);
        owner.GetProperty("ownerId").GetString().Should().Be("user-a");
        owner.GetProperty("label").GetString().Should().Be("Ash");
        owner.GetProperty("isSelf").GetBoolean().Should().BeTrue();
        owner.GetProperty("canEdit").GetBoolean().Should().BeTrue();
    }

    private async Task<HttpClient> SeededClientAsync(string userId)
    {
        var client = await _host.CreateClientAsync(userId);
        client.DefaultRequestHeaders.Add("X-CSRF-TOKEN", await _host.GetCsrfTokenAsync(client));
        return client;
    }

    [Fact]
    public async Task Settings_for_a_joint_budget_name_the_partner_and_ignore_the_personal_defaults()
    {
        var j = await JointSeed.SeedActiveAsync(_host, "sj");
        await _host.SeedAsync(db =>
        {
            // A personal default that the joint budget overrides while it is Active, and the ledger's auto-lock.
            db.Users.Single(u => u.Id == j.Partner).DefaultBudgetViewUserId = j.Stranger;
            db.Users.Single(u => u.Id == j.Ledger).AutoLockNextMonthBudget = true;
            return Task.CompletedTask;
        });

        var asPartner = await (await SeededClientAsync(j.Partner)).GetFromJsonAsync<JsonElement>("/api/settings");
        var asLedger = await (await SeededClientAsync(j.Ledger)).GetFromJsonAsync<JsonElement>("/api/settings");

        var joint = asPartner.GetProperty("joint");
        Names(joint).Should().BeEquivalentTo(["status", "ledgerIsMine", "partnerName"]);
        (joint.GetProperty("status").GetString(), joint.GetProperty("ledgerIsMine").GetBoolean(), joint.GetProperty("partnerName").GetString())
            .Should().Be(("Active", false, "Alex"));
        var ledgerJoint = asLedger.GetProperty("joint");
        (ledgerJoint.GetProperty("ledgerIsMine").GetBoolean(), ledgerJoint.GetProperty("partnerName").GetString()).Should().Be((true, "Sam"));
        asPartner.GetProperty("defaultBudgetOwnerId").ValueKind.Should().Be(JsonValueKind.Null);
        asPartner.GetProperty("defaultTransactionBudgetOwnerId").ValueKind.Should().Be(JsonValueKind.Null);
        asPartner.GetProperty("autoLockNextMonth").GetBoolean().Should().BeTrue("auto-lock is the ledger's flag");
        // The partner's owners list shows their own budget only; the joint budget is not a separate choice.
        asPartner.GetProperty("owners").EnumerateArray().Select(o => o.GetProperty("ownerId").GetString()).Should().Equal(j.Partner);
        asPartner.GetProperty("jointBudgets").GetArrayLength().Should().Be(0);
    }

    [Fact]
    public async Task Settings_lists_budgets_the_user_may_log_into_by_share_role()
    {
        var j = await JointSeed.SeedActiveAsync(_host, "sl");
        await _host.SeedAsync(db =>
        {
            db.BudgetShares.Add(new MyBudget.Features.Sharing.Domain.BudgetShare
            {
                OwnerUserId = j.Stranger, MemberUserId = j.Ledger,
                Role = MyBudget.Features.Sharing.Domain.BudgetRole.Viewer, GrantedAt = DateTimeOffset.UnixEpoch,
            });
            return Task.CompletedTask;
        });

        var s = await (await SeededClientAsync(j.Ledger)).GetFromJsonAsync<JsonElement>("/api/settings");

        var owners = s.GetProperty("owners").EnumerateArray().ToList();
        owners.Select(o => (o.GetProperty("ownerId").GetString(), o.GetProperty("canEdit").GetBoolean()))
            .Should().Equal((j.Ledger, true), (j.Stranger, false));
        s.GetProperty("jointBudgets").GetArrayLength().Should().Be(0, "a Viewer share can't be logged into");
    }

    [Fact]
    public async Task Default_owner_accepts_a_budget_shared_with_the_user_and_reads_back_until_revoked()
    {
        var j = await JointSeed.SeedActiveAsync(_host, "sd");
        var client = await SeededClientAsync(j.Partner);
        // Partner has an Editor share from the ledger user; drop the joint budget so the defaults are live.
        await _host.SeedAsync(db => { db.JointBudgets.RemoveRange(db.JointBudgets); return Task.CompletedTask; });

        (await client.PostAsJsonAsync("/api/settings/default-budget-view", new { ownerId = j.Ledger })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await client.PostAsJsonAsync("/api/settings/default-transaction-budget", new { ownerId = j.Ledger })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        var s = await client.GetFromJsonAsync<JsonElement>("/api/settings");
        s.GetProperty("defaultBudgetOwnerId").GetString().Should().Be(j.Ledger);
        s.GetProperty("defaultTransactionBudgetOwnerId").GetString().Should().Be(j.Ledger);
        s.GetProperty("jointBudgets").EnumerateArray().Select(o => o.GetProperty("ownerId").GetString()).Should().Equal(j.Ledger);

        await _host.SeedAsync(db => { db.BudgetShares.RemoveRange(db.BudgetShares); return Task.CompletedTask; });
        var after = await client.GetFromJsonAsync<JsonElement>("/api/settings");
        after.GetProperty("defaultBudgetOwnerId").ValueKind.Should().Be(JsonValueKind.Null);
        after.GetProperty("defaultTransactionBudgetOwnerId").ValueKind.Should().Be(JsonValueKind.Null);
    }

    [Fact]
    public async Task Default_transaction_budget_needs_an_editor_share_but_default_view_only_any_share()
    {
        var j = await JointSeed.SeedActiveAsync(_host, "sv");
        await _host.SeedAsync(db =>
        {
            db.BudgetShares.Add(new MyBudget.Features.Sharing.Domain.BudgetShare
            {
                OwnerUserId = j.Stranger, MemberUserId = j.Ledger,
                Role = MyBudget.Features.Sharing.Domain.BudgetRole.Viewer, GrantedAt = DateTimeOffset.UnixEpoch,
            });
            return Task.CompletedTask;
        });
        var client = await SeededClientAsync(j.Ledger);

        (await client.PostAsJsonAsync("/api/settings/default-budget-view", new { ownerId = j.Stranger })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await client.PostAsJsonAsync("/api/settings/default-transaction-budget", new { ownerId = j.Stranger })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Partner_toggling_auto_lock_changes_the_ledger_users_flag()
    {
        var j = await JointSeed.SeedActiveAsync(_host, "sa");
        var client = await SeededClientAsync(j.Partner);

        var res = await client.PostAsJsonAsync("/api/settings/budget-autolock", new { enabled = true });

        res.StatusCode.Should().Be(HttpStatusCode.OK);
        await using var db = await _host.Services.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync();
        (await db.Users.SingleAsync(u => u.Id == j.Ledger)).AutoLockNextMonthBudget.Should().BeTrue();
        (await db.Users.SingleAsync(u => u.Id == j.Partner)).AutoLockNextMonthBudget.Should().BeFalse();
        (await db.BudgetMonthLocks.AnyAsync(l => l.UserId == j.Ledger && l.LockedAuto)).Should().BeTrue();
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
