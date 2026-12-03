using FluentAssertions;
using MyBudget.Common;
using MyBudget.Data;

namespace MyBudget.Tests.Infrastructure;

/// <summary>A user's calendar date follows their stored time zone; anything missing or unknown is UTC.</summary>
public class UserCalendarTests : IClassFixture<SqliteInMemoryFixture>
{
    private readonly SqliteInMemoryFixture _fx;
    public UserCalendarTests(SqliteInMemoryFixture fx) => _fx = fx;

    // 8 pm on Jan 31 in New York is already Feb 1 in UTC.
    private static readonly DateTimeOffset JanThirtyFirstEveningEastern = new(2027, 2, 1, 1, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Today_is_the_calendar_date_in_the_given_zone()
    {
        UserCalendar.Today(JanThirtyFirstEveningEastern, "America/New_York").Should().Be(new DateOnly(2027, 1, 31));
        UserCalendar.Today(JanThirtyFirstEveningEastern, "Pacific/Auckland").Should().Be(new DateOnly(2027, 2, 1));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Not/AZone")]
    public void Today_falls_back_to_utc_for_a_missing_or_unknown_zone(string? zone)
    {
        UserCalendar.Today(JanThirtyFirstEveningEastern, zone).Should().Be(new DateOnly(2027, 2, 1));
    }

    [Fact]
    public void IsKnownZone_accepts_iana_ids_and_rejects_junk()
    {
        UserCalendar.IsKnownZone("Europe/Paris").Should().BeTrue();
        UserCalendar.IsKnownZone("UTC").Should().BeTrue();
        UserCalendar.IsKnownZone("Not/AZone").Should().BeFalse();
        UserCalendar.IsKnownZone("").Should().BeFalse();
        UserCalendar.IsKnownZone(new string('a', UserCalendar.MaxZoneIdLength + 1)).Should().BeFalse();
    }

    [Fact]
    public void LatestToday_is_the_date_in_the_zone_furthest_ahead()
    {
        var now = new DateTimeOffset(2027, 2, 1, 1, 0, 0, TimeSpan.Zero);
        UserCalendar.LatestToday(now).Should().Be(new DateOnly(2027, 2, 1));

        var lateUtc = new DateTimeOffset(2027, 2, 1, 20, 0, 0, TimeSpan.Zero);
        UserCalendar.LatestToday(lateUtc).Should().Be(new DateOnly(2027, 2, 2));
    }

    [Fact]
    public async Task TodayAsync_reads_the_users_stored_zone()
    {
        var eastern = Guid.NewGuid().ToString("N");
        var unset = Guid.NewGuid().ToString("N");
        await using (var db = _fx.CreateDbContext())
        {
            db.Users.Add(new AppUser { Id = eastern, UserName = eastern, TimeZone = "America/New_York" });
            db.Users.Add(new AppUser { Id = unset, UserName = unset });
            await db.SaveChangesAsync();
        }

        var clock = new FixedTimeProvider(JanThirtyFirstEveningEastern);
        await using var read = _fx.CreateDbContext();
        (await UserCalendar.TodayAsync(read, clock, eastern)).Should().Be(new DateOnly(2027, 1, 31));
        (await UserCalendar.TodayAsync(read, clock, unset)).Should().Be(new DateOnly(2027, 2, 1));
        (await UserCalendar.TodayAsync(read, clock, "no-such-user")).Should().Be(new DateOnly(2027, 2, 1));
    }
}
