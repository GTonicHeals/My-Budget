using FluentAssertions;
using MyBudget.Features.Versioning;

namespace MyBudget.Tests.Versioning;

public class ChangelogDataTests
{
    [Fact]
    public void Finance_defaults_to_false()
        => new ChangeItem(ChangeKind.Added, "x").Finance.Should().BeFalse();

    [Fact]
    public void Changelog_json_parses_and_versions_are_unique_newest_first()
    {
        var releases = AppChangelog.Releases;
        releases.Should().NotBeEmpty();
        releases.Select(r => r.Version).Should().OnlyHaveUniqueItems();

        var versions = releases.Select(r => Version.Parse(r.Version)).ToList();
        versions.Should().BeInDescendingOrder();

        releases.Where(r => r.IsUnreleased).Should().HaveCountLessThanOrEqualTo(1);
        releases.Skip(1).Should().OnlyContain(r => !r.IsUnreleased);
        releases.Where(r => !r.IsUnreleased).Select(r => r.Date!.Value).Should().BeInDescendingOrder();
    }

    [Fact]
    public void Money_version_is_major_minor_of_the_release_version()
        => AppChangelog.Releases.Should().OnlyContain(r =>
            r.MoneyVersion == MoneyWhatsNewService.MinorOf(r.Version));

    [Fact]
    public void Every_release_has_highlights_and_only_renderable_icons()
    {
        var known = new[] { "house", "wallet", "list", "bar-chart", "target", "users" };
        AppChangelog.Releases.Should().OnlyContain(r => r.Highlights != null && r.Highlights.Count >= 1);
        AppChangelog.Releases.SelectMany(r => r.Highlights!).Select(h => h.Icon).Should().OnlyContain(i => known.Contains(i));
    }

    [Fact]
    public void Current_version_is_newest_released()
    {
        var newestReleased = AppChangelog.Releases.First(r => !r.IsUnreleased);
        AppChangelog.CurrentVersion.Should().Be(newestReleased.Version);
        AppChangelog.CurrentVersion.Should().Be("0.4.0");
        AppChangelog.CurrentMoneyVersion.Should().Be("0.4");
    }

    [Fact]
    public void Current_money_version_skips_a_newer_release_without_one()
        => AppChangelog.CurrentMoneyVersionOf([
                new("6.6.1", new DateOnly(2026, 12, 1), []),
                new("6.6.0", new DateOnly(2026, 11, 24), [], MoneyVersion: "1.0"),
            ]).Should().Be("1.0");

    [Fact]
    public void Unreleased_money_version_is_ignored()
        => AppChangelog.CurrentMoneyVersionOf([new("Unreleased", null, [], MoneyVersion: "1.1"),
                                              new("6.6.0", new DateOnly(2026, 11, 24), [], MoneyVersion: "1.0")])
            .Should().Be("1.0");

    [Fact]
    public void Changelog_contains_no_private_wording()
    {
        using var stream = typeof(AppChangelog).Assembly.GetManifestResourceStream("changelog.json")!;
        var json = new StreamReader(stream).ReadToEnd();
        json.Should().NotContain("@");

        // The banned names are kept split so this file never spells them out.
        var squashed = json.ToLowerInvariant().Replace(" ", "").Replace("_", "");
        string[] banned = [string.Concat("pers", "onal", "man", "ager")];
        foreach (var name in banned) squashed.Should().NotContain(name);
    }
}
