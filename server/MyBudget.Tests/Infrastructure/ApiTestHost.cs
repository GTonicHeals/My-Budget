using System.Net.Http.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using MyBudget.Api;
using MyBudget.Data;

namespace MyBudget.Tests.Infrastructure;

/// <summary>
/// An in-process HTTP host for the real app (Program) over a throwaway SQLite file, for endpoint-level
/// tests. Callers authenticate with the <see cref="TestAuthHandler"/> header scheme; the real /api
/// authorization, cookie challenge behaviour and antiforgery filter all still run.
/// <para>A test-only <c>POST /api/__probe</c> sits behind <see cref="AntiforgeryFilter"/> so the CSRF
/// rule can be tested without a real mutation endpoint.</para>
/// </summary>
public sealed class ApiTestHost : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("api-host").FullName;
    private readonly WebApplicationFactory<Program> _factory;

    public ApiTestHost()
    {
        // Isolated content root: Data Protection keys and the SQLite file resolve under it.
        var contentRoot = Path.Combine(_dir, "content");
        Directory.CreateDirectory(contentRoot);
        var webRoot = Path.Combine(_dir, "wwwroot");
        Directory.CreateDirectory(webRoot);
        var dbPath = Path.Combine(_dir, "api.db");

        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseEnvironment("Development");
            b.UseContentRoot(contentRoot);
            b.UseWebRoot(webRoot);
            b.UseSetting("ConnectionStrings:DefaultConnection", $"Data Source={dbPath}");
            b.ConfigureAppConfiguration(c => c.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:DefaultConnection"] = $"Data Source={dbPath}",
            }));
            b.ConfigureServices(services =>
            {
                // Authenticate via the test header, but leave challenge/forbid on the Identity cookie so
                // the real "/api returns 401, not a redirect" behaviour is what gets exercised.
                services.AddAuthentication()
                    .AddScheme<AuthenticationSchemeOptions, TestAuthHandler>(TestAuthHandler.SchemeName, _ => { });
                services.PostConfigure<AuthenticationOptions>(o =>
                    o.DefaultAuthenticateScheme = TestAuthHandler.SchemeName);

                services.AddSingleton<IStartupFilter, ProbeStartupFilter>();
            });
        });
    }

    public IServiceProvider Services => _factory.Services;

    /// <summary>A cookie-handling client signed in as <paramref name="userId"/>, or anonymous when null.
    /// No X-CSRF-TOKEN header is set; use <see cref="GetCsrfTokenAsync"/>.</summary>
    public Task<HttpClient> CreateClientAsync(string? userId)
    {
        var client = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        if (userId is not null)
            client.DefaultRequestHeaders.Add(TestAuthHandler.UserHeader, userId);
        return Task.FromResult(client);
    }

    /// <summary>Fetches a request token for the client (which also stores the antiforgery cookie on it).</summary>
    public async Task<string> GetCsrfTokenAsync(HttpClient client)
    {
        var res = await client.GetFromJsonAsync<TokenResponse>("/api/antiforgery/token");
        return res!.Token;
    }

    public async Task SeedAsync(Func<AppDbContext, Task> seed)
    {
        var factory = _factory.Services.GetRequiredService<IDbContextFactory<AppDbContext>>();
        await using var db = await factory.CreateDbContextAsync();
        await seed(db);
        await db.SaveChangesAsync();
    }

    public void Dispose()
    {
        _factory.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private sealed record TokenResponse(string Token);

    /// <summary>Adds the test-only probe endpoint after the app's own pipeline is configured.</summary>
    private sealed class ProbeStartupFilter : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            next(app);
            app.UseEndpoints(e => e.MapGroup("/api").RequireAuthorization()
                .MapPost("/__probe", () => Results.NoContent())
                .AddEndpointFilter<AntiforgeryFilter>());
        };
    }
}
