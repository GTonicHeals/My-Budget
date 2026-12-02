using FluentAssertions;
using MyBudget.Data;
using MyBudget.Features.Versioning;
using MyBudget.Tests.Infrastructure;

namespace MyBudget.Tests.Versioning;

/// <summary>The once-per-minor launch card: seen tracking is per account and compares major.minor only.</summary>
public class MoneyWhatsNewServiceTests(SqliteInMemoryFixture fx) : IClassFixture<SqliteInMemoryFixture>
{
    [Fact]
    public async Task New_user_has_not_seen_1_0()
    {
        var id = await SeedUserAsync();
        (await new MoneyWhatsNewService(fx).HasSeenAsync(id, "1.0")).Should().BeFalse();
    }

    [Fact]
    public async Task Mark_seen_then_seen()
    {
        var id = await SeedUserAsync();
        var svc = new MoneyWhatsNewService(fx);
        await svc.MarkSeenAsync(id, "1.0");

        (await svc.HasSeenAsync(id, "1.0")).Should().BeTrue();
        await using var db = fx.CreateDbContext();
        db.Users.Single(u => u.Id == id).LastSeenMoneyVersion.Should().Be("1.0");
    }

    [Fact]
    public async Task Patch_bump_stays_seen()
    {
        var id = await SeedUserAsync(stamp: "1.0");
        (await new MoneyWhatsNewService(fx).HasSeenAsync(id, "1.0.1")).Should().BeTrue();
    }

    [Fact]
    public async Task Minor_bump_shows_again()
    {
        var id = await SeedUserAsync(stamp: "1.0");
        (await new MoneyWhatsNewService(fx).HasSeenAsync(id, "1.1")).Should().BeFalse();
    }

    [Fact]
    public async Task Null_current_version_counts_as_seen()
    {
        var id = await SeedUserAsync();
        (await new MoneyWhatsNewService(fx).HasSeenAsync(id, null)).Should().BeTrue();
    }

    [Fact]
    public async Task Seen_is_per_user()
    {
        var a = await SeedUserAsync();
        var b = await SeedUserAsync();
        var svc = new MoneyWhatsNewService(fx);
        await svc.MarkSeenAsync(a, "1.0");

        (await svc.HasSeenAsync(a, "1.0")).Should().BeTrue();
        (await svc.HasSeenAsync(b, "1.0")).Should().BeFalse();
    }

    private async Task<string> SeedUserAsync(string? stamp = null)
    {
        await using var db = fx.CreateDbContext();
        var user = TestData.User(Guid.NewGuid().ToString());
        user.LastSeenMoneyVersion = stamp;
        db.Users.Add(user);
        await db.SaveChangesAsync();
        return user.Id;
    }
}
