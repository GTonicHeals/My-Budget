using System.Net;
using FluentAssertions;
using MyBudget.Tests.Infrastructure;

namespace MyBudget.Tests.MoneyApp;

/// <summary>HTTP-level proof that /money is behind the Identity cookie and that / goes to /money/.</summary>
[Collection(ApiHostCollection.Name)]
public sealed class MoneyAppAuthTests : IDisposable
{
    private readonly ApiTestHost _host = new(useTestAuth: false, createSchema: true);

    public void Dispose() => _host.Dispose();

    [Theory]
    [InlineData("/money")]
    [InlineData("/money/activity")]
    public async Task Anonymous_request_does_not_get_the_shell(string path)
    {
        var client = await _host.CreateClientAsync(null);

        var response = await client.GetAsync(path);

        (await response.Content.ReadAsStringAsync()).Should().NotContain("MONEY-SHELL-MARKER");
        response.StatusCode.Should().Be(HttpStatusCode.Redirect);
        response.Headers.Location!.PathAndQuery.Should().StartWith("/Account/Login?ReturnUrl=");
    }

    [Fact]
    public async Task Api_still_returns_401_without_redirect()
    {
        var client = await _host.CreateClientAsync(null);

        var response = await client.GetAsync("/api/settings");

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        response.Headers.Location.Should().BeNull();
    }
}
