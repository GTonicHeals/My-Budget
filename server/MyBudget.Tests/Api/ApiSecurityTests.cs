using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using MyBudget.Tests.Infrastructure;

namespace MyBudget.Tests.Api;

[Collection(ApiHostCollection.Name)]
public sealed class ApiSecurityTests(ApiTestHostFixture fixture) : IClassFixture<ApiTestHostFixture>
{
    private ApiTestHost Host => fixture.Host;

    [Fact]
    public async Task Unauthenticated_api_request_returns_401_without_redirect()
    {
        var client = await Host.CreateClientAsync(null);

        var res = await client.GetAsync("/api/antiforgery/token");

        res.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        res.Headers.Location.Should().BeNull();
    }

    [Fact]
    public async Task Antiforgery_token_endpoint_returns_token()
    {
        var client = await Host.CreateClientAsync("user-a");

        var res = await client.GetAsync("/api/antiforgery/token");

        res.StatusCode.Should().Be(HttpStatusCode.OK);
        var body = await res.Content.ReadFromJsonAsync<Dictionary<string, string>>();
        body.Should().ContainKey("token");
        body!["token"].Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public async Task Mutation_without_csrf_header_is_rejected()
    {
        var client = await Host.CreateClientAsync("user-a");
        await Host.GetCsrfTokenAsync(client); // cookie present, header deliberately absent

        var res = await client.PostAsync("/api/__probe", null);

        res.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    // Every budget write route, including the ones that can name another owner's budget.
    public static TheoryData<string, string> BudgetWriteRoutes => new()
    {
        { "POST", "/api/budget/cap" }, { "POST", "/api/budget/default" }, { "POST", "/api/budget/copy-previous" },
        { "POST", "/api/budget/carry-plan" }, { "POST", "/api/budget/lock" },
        { "POST", "/api/transactions" }, { "PUT", "/api/transactions/1" }, { "DELETE", "/api/transactions/1" },
        { "POST", "/api/categories" }, { "PUT", "/api/categories/1" }, { "POST", "/api/categories/1/archive" },
        { "POST", "/api/recurring" }, { "PUT", "/api/recurring/1" }, { "DELETE", "/api/recurring/1" },
        { "POST", "/api/settings/default-budget-view" }, { "POST", "/api/settings/default-transaction-budget" },
        { "POST", "/api/settings/budget-autolock" },
    };

    [Theory]
    [MemberData(nameof(BudgetWriteRoutes))]
    public async Task Budget_write_routes_answer_anonymous_callers_with_401_not_a_redirect(string method, string path)
    {
        var client = await Host.CreateClientAsync(null);

        var res = await client.SendAsync(new HttpRequestMessage(new HttpMethod(method), path)
        {
            Content = JsonContent.Create(new { }),
        });

        res.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        res.Headers.Location.Should().BeNull();
    }

    [Theory]
    [MemberData(nameof(BudgetWriteRoutes))]
    public async Task Budget_write_routes_reject_a_missing_csrf_token_before_checking_any_budget(string method, string path)
    {
        var client = await Host.CreateClientAsync("user-a");
        await Host.GetCsrfTokenAsync(client); // cookie present, header deliberately absent

        var res = await client.SendAsync(new HttpRequestMessage(new HttpMethod(method), path)
        {
            Content = JsonContent.Create(new { ownerId = "someone-else" }),
        });

        res.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Mutation_with_csrf_header_passes()
    {
        var client = await Host.CreateClientAsync("user-a");
        var token = await Host.GetCsrfTokenAsync(client);
        client.DefaultRequestHeaders.Add("X-CSRF-TOKEN", token);

        var res = await client.PostAsync("/api/__probe", null);

        res.IsSuccessStatusCode.Should().BeTrue();
    }
}

public sealed class CookiePolicyTests
{
    private static async Task<string> AntiforgeryCookieAsync(IReadOnlyDictionary<string, string?>? settings, bool https)
    {
        using var host = new ApiTestHost(settings: settings);
        var client = await host.CreateClientAsync("user-a", https);
        var res = await client.GetAsync("/api/antiforgery/token");
        res.Headers.GetValues("Set-Cookie").Should().NotBeEmpty();
        return string.Join("\n", res.Headers.GetValues("Set-Cookie"));
    }

    [Fact]
    public async Task Cookies_require_https_when_configured()
    {
        var cookie = await AntiforgeryCookieAsync(new Dictionary<string, string?> { ["Cookies:RequireHttps"] = "true" }, https: true);

        cookie.Should().Contain("__Host-MyBudgetAntiforgery");
        cookie.Should().ContainEquivalentOf("secure");
    }

    [Fact]
    public async Task Cookies_are_not_secure_when_https_not_required()
    {
        var cookie = await AntiforgeryCookieAsync(new Dictionary<string, string?> { ["Cookies:RequireHttps"] = "false" }, https: false);

        cookie.Should().Contain(".AspNetCore.Antiforgery.MyBudget");
        cookie.Should().NotContainEquivalentOf("secure");
    }

    [Fact]
    public async Task Cookies_default_to_secure_in_production_when_unset()
    {
        using var host = new ApiTestHost(environment: "Production");
        var client = await host.CreateClientAsync("user-a", https: true);

        var res = await client.GetAsync("/api/antiforgery/token");

        var cookie = string.Join(", ", res.Headers.GetValues("Set-Cookie"));
        cookie.Should().Contain("__Host-MyBudgetAntiforgery");
        cookie.Should().ContainEquivalentOf("secure");
    }
}

public sealed class ForwardedHeadersTests
{
    [Fact]
    public async Task Production_login_page_behind_a_tls_proxy_renders_with_a_secure_antiforgery_cookie()
    {
        using var host = new ApiTestHost(useTestAuth: false, createSchema: true, environment: "Production");
        var client = await host.CreateClientAsync(null);
        client.DefaultRequestHeaders.Add("X-Forwarded-Proto", "https");

        var res = await client.GetAsync("/Account/Login");

        res.StatusCode.Should().Be(System.Net.HttpStatusCode.OK);
        var cookie = string.Join(", ", res.Headers.GetValues("Set-Cookie"));
        cookie.Should().Contain("__Host-MyBudgetAntiforgery");
        cookie.Should().ContainEquivalentOf("secure");
    }

    [Fact]
    public async Task Production_login_page_over_plain_http_without_the_proxy_header_fails()
    {
        // Documents the behaviour the README warns about: Secure-only antiforgery needs an https request.
        using var host = new ApiTestHost(useTestAuth: false, createSchema: true, environment: "Production");
        var client = await host.CreateClientAsync(null);

        var res = await client.GetAsync("/Account/Login");

        res.StatusCode.Should().Be(System.Net.HttpStatusCode.InternalServerError);
    }
}
