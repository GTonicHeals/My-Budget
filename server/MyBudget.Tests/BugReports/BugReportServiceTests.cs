using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MyBudget.Tests.Infrastructure;
using MyBudget.Features.BugReports.Domain;
using MyBudget.Features.BugReports.Dtos;
using MyBudget.Features.BugReports.Services;

namespace MyBudget.Tests.BugReports;

public class BugReportServiceTests(SqliteInMemoryFixture fx) : IClassFixture<SqliteInMemoryFixture>
{
    private static readonly DateTimeOffset Now = new(2026, 6, 6, 17, 0, 0, TimeSpan.Zero);

    private BugReportService NewService() => new(fx, new FixedTimeProvider(Now));

    private async Task SeedUserAsync(string userId)
    {
        await using var ctx = fx.NewContext();
        ctx.Users.Add(TestData.User(userId));
        await ctx.SaveChangesAsync();
    }

    private static BugReportInput Input(
        string title = "Chart will not open",
        string description = "Tapping the chart segment does nothing on my phone.",
        BugReportSeverity severity = BugReportSeverity.Medium,
        string? page = "/")
        => new(title, description, severity, page);

    [Fact]
    public async Task Create_persists_a_report_under_the_acting_user_with_Open_status()
    {
        const string user = "bug-create";
        await SeedUserAsync(user);
        var svc = NewService();

        var saved = await svc.CreateAsync(user, Input(), appVersion: "v0.3.0");

        saved.Id.Should().BeGreaterThan(0);
        saved.UserId.Should().Be(user);
        saved.Status.Should().Be(BugReportStatus.Open);
        saved.CreatedAt.Should().Be(Now);
        saved.UpdatedAt.Should().Be(Now);
        saved.AppVersion.Should().Be("v0.3.0");

        await using var ctx = fx.NewContext();
        (await ctx.BugReports.SingleAsync(r => r.Id == saved.Id)).Title.Should().Be("Chart will not open");
    }

    [Fact]
    public async Task Create_trims_whitespace_and_caps_oversized_fields()
    {
        const string user = "bug-cap";
        await SeedUserAsync(user);
        var svc = NewService();

        var longTitle = new string('a', BugReport.TitleMaxLength + 50);
        var longDescription = new string('b', BugReport.DescriptionMaxLength + 200);

        var saved = await svc.CreateAsync(user, Input(
            title: "   " + longTitle + "   ",
            description: "\t" + longDescription + "\n"));

        saved.Title.Length.Should().Be(BugReport.TitleMaxLength);
        saved.Description.Length.Should().Be(BugReport.DescriptionMaxLength);
        saved.Title.Should().StartWith("aaaa"); // trim stripped leading whitespace before the cap
    }

    [Fact]
    public async Task Create_throws_when_title_or_description_is_empty()
    {
        const string user = "bug-validate";
        await SeedUserAsync(user);
        var svc = NewService();

        await ((Func<Task>)(() => svc.CreateAsync(user, Input(title: "   "))))
            .Should().ThrowAsync<ArgumentException>().WithMessage("*Title*");

        await ((Func<Task>)(() => svc.CreateAsync(user, Input(description: ""))))
            .Should().ThrowAsync<ArgumentException>().WithMessage("*Description*");

        // Nothing should have been persisted by the rejected calls.
        await using var ctx = fx.NewContext();
        (await ctx.BugReports.CountAsync(r => r.UserId == user)).Should().Be(0);
    }

    [Fact]
    public async Task GetMine_returns_only_the_users_own_reports_newest_first()
    {
        const string mine = "bug-mine";
        const string theirs = "bug-other";
        await SeedUserAsync(mine);
        await SeedUserAsync(theirs);
        var svcMine = new BugReportService(fx, new FixedTimeProvider(Now));
        var svcTheirs = new BugReportService(fx, new FixedTimeProvider(Now.AddMinutes(-5)));

        await svcTheirs.CreateAsync(theirs, Input(title: "Their report"));
        // Two of mine — second one is later, so it should appear first.
        await new BugReportService(fx, new FixedTimeProvider(Now.AddMinutes(-1)))
            .CreateAsync(mine, Input(title: "Older mine"));
        await svcMine.CreateAsync(mine, Input(title: "Newer mine"));

        var result = await svcMine.GetMineAsync(mine);

        result.Should().HaveCount(2);
        result.Select(r => r.Title).Should().Equal("Newer mine", "Older mine");
        result.Should().OnlyContain(r => r.UserId == mine);
    }

    [Fact]
    public async Task Get_returns_null_for_a_report_owned_by_another_user()
    {
        const string mine = "bug-fetch-mine";
        const string theirs = "bug-fetch-other";
        await SeedUserAsync(mine);
        await SeedUserAsync(theirs);
        var svc = NewService();
        var theirReport = await svc.CreateAsync(theirs, Input(title: "Not yours"));

        (await svc.GetAsync(mine, theirReport.Id)).Should().BeNull();
        (await svc.GetAsync(theirs, theirReport.Id))!.Id.Should().Be(theirReport.Id);
    }

    [Fact]
    public async Task DeleteMine_removes_only_the_owners_own_report()
    {
        const string mine = "bug-del-mine";
        const string theirs = "bug-del-other";
        await SeedUserAsync(mine);
        await SeedUserAsync(theirs);
        var svc = NewService();
        var theirs1 = await svc.CreateAsync(theirs, Input(title: "Not yours"));
        var mine1 = await svc.CreateAsync(mine, Input(title: "Mine"));

        // Cross-user delete is a silent no-op (returns false), the row stays put.
        (await svc.DeleteMineAsync(mine, theirs1.Id)).Should().BeFalse();
        await using (var ctx = fx.NewContext())
            (await ctx.BugReports.AnyAsync(r => r.Id == theirs1.Id)).Should().BeTrue();

        // Same call against the owner succeeds and the row is gone.
        (await svc.DeleteMineAsync(mine, mine1.Id)).Should().BeTrue();
        await using (var ctx = fx.NewContext())
            (await ctx.BugReports.AnyAsync(r => r.Id == mine1.Id)).Should().BeFalse();

        // Idempotent: deleting again returns false rather than throwing.
        (await svc.DeleteMineAsync(mine, mine1.Id)).Should().BeFalse();
    }
}
