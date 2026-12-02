using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Constraints;
using Microsoft.AspNetCore.Routing.Patterns;
using Microsoft.AspNetCore.Routing.Template;
using Microsoft.Extensions.DependencyInjection;
using MyBudget.MoneyApp;

namespace MyBudget.Tests.MoneyApp;

public sealed class MoneyAppEndpointsTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("money-tests").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void ServeShell_returns_503_text_when_index_missing()
    {
        var result = MoneyAppEndpoints.ServeShell(Path.Combine(_dir, "index.html"), new DefaultHttpContext());

        var content = result.Should().BeOfType<ContentHttpResult>().Subject;
        content.StatusCode.Should().Be(503);
        content.ContentType.Should().StartWith("text/plain");
        content.ResponseContent.Should().Be("The frontend hasn't been built. Run npm run build at the repo root.");
    }

    [Theory]
    [InlineData(null, "light")]
    [InlineData("PokeMidnight", "dark")]
    [InlineData("BudgetDark", "dark")]
    [InlineData("PokeDaylight", "light")]
    [InlineData("BudgetLight", "light")]
    [InlineData("garbage", "light")]
    public async Task ServeShell_sets_data_theme_from_pm_theme_cookie(string? cookie, string expected)
    {
        var index = Path.Combine(_dir, "index.html");
        File.WriteAllText(index, "<!doctype html><html lang=\"en\" data-theme=\"light\"><head></head></html>");
        var http = new DefaultHttpContext();
        if (cookie is not null) http.Request.Headers.Cookie = $"pm-theme={cookie}";
        http.Response.Body = new MemoryStream();
        http.RequestServices = new ServiceCollection().AddLogging().BuildServiceProvider();

        var result = MoneyAppEndpoints.ServeShell(index, http);
        await result.ExecuteAsync(http);

        http.Response.Body.Position = 0;
        var body = await new StreamReader(http.Response.Body).ReadToEndAsync();
        body.Should().Contain($"<html lang=\"en\" data-theme=\"{expected}\">");
        http.Response.ContentType.Should().StartWith("text/html");
        http.Response.Headers.CacheControl.ToString().Should().Contain("no-store");
    }

    [Theory]
    [InlineData("/money/assets/index-abc123.js", "public, max-age=31536000, immutable")]
    [InlineData("/money/favicon.svg", "no-cache")]
    [InlineData("/other/app.js", null)]
    public void AssetCacheControl_by_path(string path, string? expected)
        => MoneyAppEndpoints.AssetCacheControl(new PathString(path)).Should().Be(expected);

    [Theory]
    [InlineData("/money/budgets", true)]
    [InlineData("/money/analyze/category/3", true)]
    [InlineData("/money/assets/missing.js", false)]
    [InlineData("/money/assets/index-abc123.js", false)]
    public void Fallback_route_matches_client_routes_but_not_file_paths(string path, bool matches)
    {
        var pattern = RoutePatternFactory.Parse(MoneyAppEndpoints.FallbackPattern);
        var catchAll = pattern.GetParameter("path")!;
        catchAll.IsCatchAll.Should().BeTrue();
        catchAll.ParameterPolicies.Select(p => p.Content).Should().Equal("nonfile");

        var values = new RouteValueDictionary();
        new TemplateMatcher(TemplateParser.Parse(MoneyAppEndpoints.FallbackPattern), new RouteValueDictionary())
            .TryMatch(new PathString(path), values).Should().BeTrue();
        new NonFileNameRouteConstraint()
            .Match(null, null, "path", values, RouteDirection.IncomingRequest).Should().Be(matches);
    }
}
