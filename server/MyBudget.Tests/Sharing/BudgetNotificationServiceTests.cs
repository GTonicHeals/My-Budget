using FluentAssertions;
using MyBudget.Tests.Infrastructure;
using MyBudget.Features.Sharing.Domain;
using MyBudget.Features.Sharing.Services;

namespace MyBudget.Tests.Sharing;

public class BudgetNotificationServiceTests(SqliteInMemoryFixture fx) : IClassFixture<SqliteInMemoryFixture>
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 22, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly Today = new(2026, 11, 22);

    private static BudgetNotification N(BudgetNotificationKind k, long? oldM = null, long? newM = null,
        int? year = 2026, int? month = 12, string? cat = "Groceries") => new()
    {
        Kind = k, OldMinor = oldM, NewMinor = newM, Year = year, Month = month, CategoryName = cat,
    };

    public static IEnumerable<object?[]> Cases() =>
    [
        [BudgetNotificationKind.CapChanged, 50000L, 60000L, 2026, 12, "Sam set Groceries to $600 for December (was $500)"],
        [BudgetNotificationKind.CapChanged, null, 60000L, 2026, 12, "Sam set Groceries to $600 for December"],
        [BudgetNotificationKind.CapChanged, 50000L, 0L, 2026, 12, "Sam cleared the Groceries budget for December"],
        [BudgetNotificationKind.CapChanged, 50000L, 60000L, 2027, 1, "Sam set Groceries to $600 for January 2027 (was $500)"],
        [BudgetNotificationKind.CapChanged, 50000L, 60050L, 2026, 12, "Sam set Groceries to $600.50 for December (was $500)"],
        [BudgetNotificationKind.DefaultChanged, 0L, 60000L, null, null, "Sam set Groceries's monthly default to $600"],
        [BudgetNotificationKind.DefaultChanged, 50000L, 60000L, null, null, "Sam set Groceries's monthly default to $600 (was $500)"],
        [BudgetNotificationKind.DefaultChanged, 50000L, 0L, null, null, "Sam removed Groceries's monthly default"],
        [BudgetNotificationKind.CopiedPrevious, null, null, 2026, 12, "Sam copied last month's budgets into December"],
        [BudgetNotificationKind.CategoryAdded, null, null, null, null, "Sam added the Groceries category"],
        [BudgetNotificationKind.CategoryRenamed, null, null, null, null, "Sam renamed Groceries to Food"],
        [BudgetNotificationKind.CategoryArchived, null, null, null, null, "Sam archived Groceries"],
        [BudgetNotificationKind.CategoryRestored, null, null, null, null, "Sam restored Groceries"],
        [BudgetNotificationKind.JointProposed, null, null, null, null, "Sam invited you to share one budget"],
        [BudgetNotificationKind.JointAccepted, null, null, null, null, "Sam accepted — you now share one budget"],
        [BudgetNotificationKind.JointDeclined, null, null, null, null, "Sam declined the joint budget"],
        [BudgetNotificationKind.JointLeft, null, null, null, null, "Sam left the joint budget"],
    ];

    [Theory, MemberData(nameof(Cases))]
    public void Text_templates_match_spec(BudgetNotificationKind k, long? oldM, long? newM, int? year, int? month, string expected) =>
        BudgetNotificationText.Build(N(k, oldM, newM, year, month), "Sam", "Food", Today).Should().Be(expected);

    [Fact]
    public void Missing_category_and_rename_fall_back()
    {
        BudgetNotificationText.Build(N(BudgetNotificationKind.CategoryAdded, cat: null), "Sam", null, Today)
            .Should().Be("Sam added a category");
        BudgetNotificationText.Build(N(BudgetNotificationKind.CategoryRenamed), "Sam", null, Today)
            .Should().Be("Sam renamed Groceries to a new name");
    }

    [Fact]
    public async Task Text_never_contains_an_email()
    {
        var (r, a) = ("ns1-R", "ns1-A");
        await using (var db = fx.NewContext())
        {
            var au = TestData.User(a); au.DisplayName = null; au.Email = "sam.private@example.test"; au.NormalizedEmail = au.Email.ToUpperInvariant();
            db.Users.AddRange(TestData.User(r), au);
            db.BudgetNotifications.Add(new BudgetNotification
            {
                RecipientUserId = r, ActorUserId = a, LedgerUserId = r, Kind = BudgetNotificationKind.JointLeft, CreatedAt = T0,
            });
            await db.SaveChangesAsync();
        }
        var feed = await new BudgetNotificationService(fx, new FixedTimeProvider(T0)).GetAsync(r, 50);
        feed.Items.Single().Text.Should().Be("Partner left the joint budget").And.NotContain("@").And.NotContain("example");
    }

    /// <summary>A clock whose server-local zone is far ahead of UTC, so local and UTC dates fall in different years.</summary>
    private sealed class AheadOfUtcClock(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
        public override TimeZoneInfo LocalTimeZone { get; } =
            TimeZoneInfo.CreateCustomTimeZone("utc-plus-14", TimeSpan.FromHours(14), "UTC+14", "UTC+14");
    }

    [Fact]
    public async Task This_year_is_the_UTC_year_not_the_server_local_one()
    {
        // 20:00 UTC on 31 Dec 2026 is already 2027 at UTC+14; the feed must still treat December 2026 as this year.
        var (r, a) = ("ns-utc-R", "ns-utc-A");
        await using (var db = fx.NewContext())
        {
            var au = TestData.User(a); au.DisplayName = "Sam";
            db.Users.AddRange(TestData.User(r), au);
            db.BudgetNotifications.Add(new BudgetNotification
            {
                RecipientUserId = r, ActorUserId = a, LedgerUserId = r, Kind = BudgetNotificationKind.CopiedPrevious,
                Year = 2026, Month = 12, CreatedAt = T0,
            });
            await db.SaveChangesAsync();
        }
        var clock = new AheadOfUtcClock(new DateTimeOffset(2026, 12, 31, 20, 0, 0, TimeSpan.Zero));

        var feed = await new BudgetNotificationService(fx, clock).GetAsync(r, 50);

        feed.Items.Single().Text.Should().Be("Sam copied last month's budgets into December");
    }

    [Fact]
    public async Task Null_actor_reads_Your_partner()
    {
        var r = "ns5-R";
        await using (var db = fx.NewContext())
        {
            db.Users.Add(TestData.User(r));
            db.BudgetNotifications.Add(new BudgetNotification
            {
                RecipientUserId = r, ActorUserId = null, LedgerUserId = r, Kind = BudgetNotificationKind.JointLeft, CreatedAt = T0,
            });
            await db.SaveChangesAsync();
        }
        var feed = await new BudgetNotificationService(fx, new FixedTimeProvider(T0)).GetAsync(r, 50);
        feed.Items.Single().Text.Should().Be("Your partner left the joint budget");
    }

    private async Task<(string R, string O, int[] RIds, int[] OIds)> SeedFeed(string p)
    {
        var (r, o, a) = ($"{p}-R", $"{p}-O", $"{p}-A");
        await using var db = fx.NewContext();
        var au = TestData.User(a); au.DisplayName = "Sam";
        db.Users.AddRange(TestData.User(r), TestData.User(o), au);
        BudgetNotification Mk(string rec, int min, bool read) => new()
        {
            RecipientUserId = rec, ActorUserId = a, LedgerUserId = r, Kind = BudgetNotificationKind.JointLeft,
            CreatedAt = T0.AddMinutes(min), ReadAt = read ? T0 : null,
        };
        var rows = new[] { Mk(r, 1, false), Mk(r, 2, false), Mk(r, 3, true) };
        var others = new[] { Mk(o, 4, false) };
        db.BudgetNotifications.AddRange(rows);
        db.BudgetNotifications.AddRange(others);
        await db.SaveChangesAsync();
        return (r, o, rows.Select(x => x.Id).ToArray(), others.Select(x => x.Id).ToArray());
    }

    [Fact]
    public async Task Feed_is_recipient_scoped_newest_first_with_total_unread()
    {
        var s = await SeedFeed("ns3");
        var svc = new BudgetNotificationService(fx, new FixedTimeProvider(T0));
        var feed = await svc.GetAsync(s.R, 1);
        feed.Items.Should().ContainSingle().Which.Id.Should().Be(s.RIds[2]);
        feed.Unread.Should().Be(2);
        var all = await svc.GetAsync(s.R, 50);
        all.Items.Select(i => i.Id).Should().Equal(s.RIds[2], s.RIds[1], s.RIds[0]);
        all.Items.Select(i => i.Read).Should().Equal(true, false, false);
        (await svc.GetAsync(s.R, 0)).Items.Should().HaveCount(1);
        (await svc.GetAsync(s.R, 1000)).Items.Should().HaveCount(3);
    }

    [Fact]
    public async Task MarkRead_null_marks_all_and_foreign_ids_are_ignored()
    {
        var s = await SeedFeed("ns4");
        var svc = new BudgetNotificationService(fx, new FixedTimeProvider(T0));
        (await svc.MarkReadAsync(s.R, [s.OIds[0]])).Should().Be(0);
        (await svc.GetAsync(s.O, 50)).Unread.Should().Be(1);
        (await svc.MarkReadAsync(s.R, [s.RIds[0]])).Should().Be(1);
        (await svc.GetAsync(s.R, 50)).Unread.Should().Be(1);
        (await svc.MarkReadAsync(s.R, null)).Should().Be(1);
        (await svc.GetAsync(s.R, 50)).Unread.Should().Be(0);
        (await svc.GetAsync(s.O, 50)).Unread.Should().Be(1);
    }

    [Fact]
    public async Task Take_is_clamped_to_one_through_one_hundred()
    {
        var (r, a) = ("ns6-R", "ns6-A");
        await using (var db = fx.NewContext())
        {
            var au = TestData.User(a); au.DisplayName = "Sam";
            db.Users.AddRange(TestData.User(r), au);
            for (var i = 0; i < 120; i++)
                db.BudgetNotifications.Add(new BudgetNotification
                {
                    RecipientUserId = r, ActorUserId = a, LedgerUserId = r, Kind = BudgetNotificationKind.JointLeft,
                    CreatedAt = T0.AddMinutes(i),
                });
            await db.SaveChangesAsync();
        }
        var svc = new BudgetNotificationService(fx, new FixedTimeProvider(T0));

        (await svc.GetAsync(r, -3)).Items.Should().HaveCount(1);
        (await svc.GetAsync(r, 0)).Items.Should().HaveCount(1);
        (await svc.GetAsync(r, 100)).Items.Should().HaveCount(100);
        var capped = await svc.GetAsync(r, 5000);
        capped.Items.Should().HaveCount(100);
        capped.Unread.Should().Be(120);   // unread counts every row, not just the page
    }
}
