using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using MyBudget.Features.Sharing.Domain;
using MyBudget.Tests.Infrastructure;

namespace MyBudget.Tests.Api;

/// <summary>GET /api/notifications and POST /api/notifications/read: recipient-scoped, cookie auth, CSRF on the POST.</summary>
[Collection(ApiHostCollection.Name)]
public sealed class NotificationsApiTests : IDisposable
{
    private readonly ApiTestHost _host = new(createSchema: true);

    public void Dispose() => _host.Dispose();

    private async Task<HttpClient> ClientAsync(string userId)
    {
        var client = await _host.CreateClientAsync(userId);
        client.DefaultRequestHeaders.Add("X-CSRF-TOKEN", await _host.GetCsrfTokenAsync(client));
        return client;
    }

    private async Task<(JointSeed.Joint J, int[] LedgerIds)> SeedAsync(string prefix, int ledgerRows = 1)
    {
        var j = await JointSeed.SeedActiveAsync(_host, prefix);
        var ledgerIds = new List<BudgetNotification>();
        await _host.SeedAsync(db =>
        {
            for (var i = 0; i < ledgerRows; i++)
                ledgerIds.Add(new BudgetNotification
                {
                    RecipientUserId = j.Ledger, ActorUserId = j.Partner, LedgerUserId = j.Ledger,
                    Kind = BudgetNotificationKind.JointLeft, CreatedAt = DateTimeOffset.UtcNow.AddMinutes(i),
                });
            db.BudgetNotifications.AddRange(ledgerIds);
            db.BudgetNotifications.Add(new BudgetNotification
            {
                RecipientUserId = j.Partner, ActorUserId = j.Ledger, LedgerUserId = j.Ledger,
                Kind = BudgetNotificationKind.JointLeft, CreatedAt = DateTimeOffset.UtcNow,
            });
            return Task.CompletedTask;
        });
        return (j, ledgerIds.Select(n => n.Id).ToArray());
    }

    private static async Task<JsonElement> FeedAsync(HttpClient c, string url = "/api/notifications")
    {
        var res = await c.GetAsync(url);
        res.StatusCode.Should().Be(HttpStatusCode.OK);
        return await res.Content.ReadFromJsonAsync<JsonElement>();
    }

    [Fact]
    public async Task Get_notifications_returns_only_the_callers_in_the_frozen_shape()
    {
        var (j, _) = await SeedAsync("nap1");
        var c = await ClientAsync(j.Ledger);

        var json = await FeedAsync(c, "/api/notifications?take=50");

        json.GetProperty("unread").GetInt32().Should().Be(1);
        var item = json.GetProperty("items").EnumerateArray().Should().ContainSingle().Subject;
        item.GetProperty("text").GetString().Should().Be("Sam left the joint budget");
        item.GetProperty("kind").GetString().Should().Be("JointLeft");
        item.GetProperty("read").GetBoolean().Should().BeFalse();
        item.GetProperty("id").GetInt32().Should().BeGreaterThan(0);
        item.GetProperty("createdAt").GetString().Should().NotBeNullOrEmpty();
    }

    [Fact]
    public async Task Post_read_marks_only_mine_and_requires_a_csrf_token()
    {
        var (j, _) = await SeedAsync("nap2");
        var noToken = await _host.CreateClientAsync(j.Ledger);
        var rejected = await noToken.PostAsJsonAsync("/api/notifications/read", new { });
        rejected.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await rejected.Content.ReadAsStringAsync()).Should().Contain("Invalid or missing antiforgery token.");

        var c = await ClientAsync(j.Ledger);
        (await c.PostAsJsonAsync("/api/notifications/read", new { ids = (int[]?)null })).StatusCode.Should().Be(HttpStatusCode.NoContent);

        (await FeedAsync(c)).GetProperty("unread").GetInt32().Should().Be(0);
        var other = await ClientAsync(j.Partner);
        (await FeedAsync(other)).GetProperty("unread").GetInt32().Should().Be(1);
    }

    [Fact]
    public async Task Read_with_other_users_ids_changes_nothing()
    {
        var (j, ledgerIds) = await SeedAsync("nap3");
        var partner = await ClientAsync(j.Partner);

        (await partner.PostAsJsonAsync("/api/notifications/read", new { ids = ledgerIds })).StatusCode
            .Should().Be(HttpStatusCode.NoContent);

        var ledger = await ClientAsync(j.Ledger);
        (await FeedAsync(ledger)).GetProperty("unread").GetInt32().Should().Be(1);
        (await FeedAsync(partner)).GetProperty("unread").GetInt32().Should().Be(1);
    }

    [Fact]
    public async Task Read_with_ids_marks_only_those()
    {
        var (j, ids) = await SeedAsync("nap4", ledgerRows: 2);
        var c = await ClientAsync(j.Ledger);

        await c.PostAsJsonAsync("/api/notifications/read", new { ids = new[] { ids[0] } });

        var items = (await FeedAsync(c)).GetProperty("items").EnumerateArray().ToList();
        items.Single(i => i.GetProperty("id").GetInt32() == ids[0]).GetProperty("read").GetBoolean().Should().BeTrue();
        items.Single(i => i.GetProperty("id").GetInt32() == ids[1]).GetProperty("read").GetBoolean().Should().BeFalse();
    }

    [Fact]
    public async Task Take_is_clamped_to_one_through_one_hundred()
    {
        var (j, _) = await SeedAsync("nap5", ledgerRows: 3);
        var c = await ClientAsync(j.Ledger);

        (await FeedAsync(c, "/api/notifications?take=0")).GetProperty("items").GetArrayLength().Should().Be(1);
        (await FeedAsync(c, "/api/notifications?take=-5")).GetProperty("items").GetArrayLength().Should().Be(1);
        (await FeedAsync(c, "/api/notifications?take=2")).GetProperty("items").GetArrayLength().Should().Be(2);
        (await FeedAsync(c, "/api/notifications?take=1000")).GetProperty("items").GetArrayLength().Should().Be(3);
    }

    [Fact]
    public async Task Unauthenticated_gets_401_not_a_redirect()
    {
        var anon = await _host.CreateClientAsync(null);
        (await anon.GetAsync("/api/notifications")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await anon.PostAsJsonAsync("/api/notifications/read", new { })).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }
}
