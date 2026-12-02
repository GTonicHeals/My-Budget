using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using MyBudget.Api;
using MyBudget.Features.Versioning;
using MyBudget.Tests.Infrastructure;

namespace MyBudget.Tests.Api;

/// <summary>/api/changelog and /api/money/whats-new: projection, cookie auth, per-user seen state, CSRF on the POST.</summary>
[Collection(ApiHostCollection.Name)]
public sealed class ChangelogApiTests : IDisposable
{
    private readonly ApiTestHost H = new(createSchema: true);

    public void Dispose() => H.Dispose();

    private async Task<HttpClient> ClientAsync(string id)
    {
        await H.SeedAsync(db => { db.Users.Add(TestData.User(id)); return Task.CompletedTask; });
        return await H.ClientForAsync(id);
    }

    [Fact]
    public void Finance_flag_is_projected()
    {
        var releases = new List<Release>
        {
            new("Unreleased", null, new List<ChangeItem>
            {
                new(ChangeKind.Added, "A", null, Finance: true),
                new(ChangeKind.Fixed, "B"),
            }),
            new("1.0", new DateOnly(2026, 11, 3), new List<ChangeItem>
            {
                new(ChangeKind.Removed, "C", "d", Finance: true),
            }),
        };

        var response = ApiEndpoints.BuildChangelogResponse(releases, "1.0", null);

        response.CurrentVersion.Should().Be("1.0");
        response.Releases[0].IsUnreleased.Should().BeTrue();
        response.Releases[0].Date.Should().BeNull();
        response.Releases[0].Changes[0].Should().Be(new ChangelogItemResponse("Added", "A", null, true));
        response.Releases[0].Changes[1].Finance.Should().BeFalse();
        response.Releases[1].Date.Should().Be("2026-11-03");
        response.Releases[1].Changes[0].Should().Be(new ChangelogItemResponse("Removed", "C", "d", true));
    }

    [Fact]
    public void Money_version_and_highlights_are_projected()
    {
        var releases = new List<Release>
        {
            new("6.6.0", new DateOnly(2026, 11, 24), new List<ChangeItem>(),
                MoneyVersion: "1.0", Highlights: [new MoneyHighlight("house", "Home", "x")]),
            new("6.5.0", new DateOnly(2026, 11, 21), new List<ChangeItem>()),
        };

        var response = ApiEndpoints.BuildChangelogResponse(releases, "6.6.0", "1.0");

        response.CurrentMoneyVersion.Should().Be("1.0");
        response.Releases[0].MoneyVersion.Should().Be("1.0");
        response.Releases[0].Highlights[0].Should().Be(new ChangelogHighlightResponse("house", "Home", "x"));
        response.Releases[1].MoneyVersion.Should().BeNull();
        response.Releases[1].Highlights.Should().BeEmpty();
    }

    [Fact]
    public async Task Changelog_endpoint_returns_the_real_data_and_requires_auth()
    {
        using var anon = await H.CreateClientAsync(null);
        (await anon.GetAsync("/api/changelog")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        var c = await ClientAsync("cl1");
        var body = await c.GetFromJsonAsync<JsonElement>("/api/changelog");
        body.GetProperty("currentVersion").GetString().Should().Be(AppChangelog.CurrentVersion);
        body.GetProperty("currentMoneyVersion").GetString().Should().Be(AppChangelog.CurrentMoneyVersion);
        var releases = body.GetProperty("releases");
        releases.GetArrayLength().Should().Be(AppChangelog.Releases.Count);
        releases[0].GetProperty("changes")[0].GetProperty("kind").GetString().Should().Be("Added");
        releases.EnumerateArray().SelectMany(r => r.GetProperty("changes").EnumerateArray())
            .Should().Contain(c2 => c2.GetProperty("finance").GetBoolean());
    }

    [Fact]
    public async Task Whats_new_is_unseen_until_marked_and_seen_is_per_user()
    {
        var a = await ClientAsync("wn-a");
        var b = await ClientAsync("wn-b");

        var first = await a.GetFromJsonAsync<JsonElement>("/api/money/whats-new");
        first.GetProperty("currentVersion").GetString().Should().Be(AppChangelog.CurrentMoneyVersion);
        first.GetProperty("seen").GetBoolean().Should().BeFalse();

        (await a.PostAsync("/api/money/whats-new/seen", null)).StatusCode.Should().Be(HttpStatusCode.NoContent);

        (await a.GetFromJsonAsync<JsonElement>("/api/money/whats-new")).GetProperty("seen").GetBoolean().Should().BeTrue();
        (await b.GetFromJsonAsync<JsonElement>("/api/money/whats-new")).GetProperty("seen").GetBoolean().Should().BeFalse();
    }

    [Fact]
    public async Task Seen_body_is_ignored_and_stamps_the_server_version()
    {
        var c = await ClientAsync("wn-body");
        (await c.PostAsJsonAsync("/api/money/whats-new/seen", new { version = "99.9", userId = "someone-else" }))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);

        var stamp = await H.QueryAsync(db => Task.FromResult(db.Users.Single(u => u.Id == "wn-body").LastSeenMoneyVersion));
        stamp.Should().Be(AppChangelog.CurrentMoneyVersion);
    }

    [Fact]
    public async Task Seen_requires_auth_and_a_csrf_token()
    {
        using var anon = await H.CreateClientAsync(null);
        (await anon.PostAsync("/api/money/whats-new/seen", null)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        await H.SeedAsync(db => { db.Users.Add(TestData.User("wn-csrf")); return Task.CompletedTask; });
        var noToken = H.RawClientFor("wn-csrf");
        (await noToken.PostAsync("/api/money/whats-new/seen", null)).StatusCode.Should().NotBe(HttpStatusCode.NoContent);
    }
}
