using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using MyBudget.Data;
using MyBudget.Tests.Infrastructure;

namespace MyBudget.Tests.Api;

/// <summary>
/// The browser's zone (X-Time-Zone) is saved on the user, and the server's month boundaries follow it:
/// at 8 pm on Jan 31 in New York the next month is still February, although it is already Feb 1 in UTC.
/// </summary>
[Collection(ApiHostCollection.Name)]
public sealed class TimeZoneApiTests : IDisposable
{
    private static readonly DateTimeOffset JanThirtyFirstEveningEastern = new(2027, 2, 1, 1, 0, 0, TimeSpan.Zero);
    private readonly ApiTestHost _host = new(createSchema: true, configureServices: s =>
        s.AddSingleton<TimeProvider>(new FixedTimeProvider(JanThirtyFirstEveningEastern)));

    public void Dispose() => _host.Dispose();

    private async Task<HttpClient> ClientAsync(string userId, string? zoneHeader)
    {
        await _host.SeedAsync(db =>
        {
            db.Users.Add(TestData.User(userId));
            return Task.CompletedTask;
        });
        var client = await _host.CreateClientAsync(userId);
        if (zoneHeader is not null)
            client.DefaultRequestHeaders.Add("X-Time-Zone", zoneHeader);
        return client;
    }

    private Task<string?> StoredZoneAsync(string userId) =>
        _host.QueryAsync(db => Task.FromResult(db.Users.Single(u => u.Id == userId).TimeZone));

    [Fact]
    public async Task A_request_saves_the_browsers_zone_on_the_user()
    {
        var client = await ClientAsync("tz-save", "America/New_York");

        await client.GetAsync("/api/settings");

        (await StoredZoneAsync("tz-save")).Should().Be("America/New_York");
    }

    [Fact]
    public async Task A_new_zone_replaces_the_saved_one()
    {
        var client = await ClientAsync("tz-move", "America/New_York");
        await client.GetAsync("/api/settings");

        client.DefaultRequestHeaders.Remove("X-Time-Zone");
        client.DefaultRequestHeaders.Add("X-Time-Zone", "Europe/Paris");
        await client.GetAsync("/api/settings");

        (await StoredZoneAsync("tz-move")).Should().Be("Europe/Paris");
    }

    [Fact]
    public async Task An_unknown_or_missing_zone_leaves_the_saved_one_alone()
    {
        var client = await ClientAsync("tz-junk", "America/New_York");
        await client.GetAsync("/api/settings");

        client.DefaultRequestHeaders.Remove("X-Time-Zone");
        await client.GetAsync("/api/settings");
        client.DefaultRequestHeaders.Add("X-Time-Zone", "Not/AZone");
        await client.GetAsync("/api/settings");

        (await StoredZoneAsync("tz-junk")).Should().Be("America/New_York");
    }

    [Fact]
    public async Task The_lock_banners_next_month_follows_the_users_zone()
    {
        var eastern = await ClientAsync("tz-lock-east", "America/New_York");
        var utc = await ClientAsync("tz-lock-utc", zoneHeader: null);

        var east = await eastern.GetFromJsonAsync<JsonElement>("/api/budget/lock");
        var plain = await utc.GetFromJsonAsync<JsonElement>("/api/budget/lock");

        east.GetProperty("monthLabel").GetString().Should().Be("February 2027");
        plain.GetProperty("monthLabel").GetString().Should().Be("March 2027");
    }
}
