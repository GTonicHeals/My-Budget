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
/// tests. By default callers authenticate with the <see cref="TestAuthHandler"/> header scheme; the real
/// /api authorization, cookie challenge behaviour and antiforgery filter all still run. Pass
/// <c>useTestAuth: false</c> to exercise the real Identity cookie flow (account pages) instead.
/// <para>A test-only <c>POST /api/__probe</c> sits behind <see cref="AntiforgeryFilter"/> so the CSRF
/// rule can be tested without a real mutation endpoint.</para>
/// </summary>
public sealed class ApiTestHost : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("api-host").FullName;
    private readonly WebApplicationFactory<Program> _factory;

    /// <param name="useTestAuth">Install <see cref="TestAuthHandler"/> as the authenticate scheme.</param>
    /// <param name="settings">Extra configuration values, e.g. <c>Email:Smtp:Host</c>.</param>
    /// <param name="configureServices">Extra service overrides, applied after the app's own registrations.</param>
    /// <param name="createSchema">Create the database schema in the host's throwaway SQLite file (tests that
    /// touch Identity tables). Production creates it through migrations, never here.</param>
    /// <param name="runBackgroundGenerator">Keep the recurring-transaction hosted service; off by default so no test races a background pass.</param>
    /// <param name="environment">The hosting environment (Production to exercise the secure-by-default settings).</param>
    /// <param name="createWebRoot">Create the wwwroot directory; false leaves WebRootPath null, as in a bare checkout.</param>
    public ApiTestHost(
        bool useTestAuth = true,
        IReadOnlyDictionary<string, string?>? settings = null,
        Action<IServiceCollection>? configureServices = null,
        bool createSchema = false,
        bool runBackgroundGenerator = false,
        string environment = "Development",
        bool createWebRoot = true)
    {
        // Isolated content root: Data Protection keys and the SQLite file resolve under it.
        var contentRoot = Path.Combine(_dir, "content");
        Directory.CreateDirectory(contentRoot);
        var webRoot = Path.Combine(_dir, "wwwroot");
        if (createWebRoot)
            Directory.CreateDirectory(webRoot);
        var dbPath = Path.Combine(_dir, "api.db");

        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseEnvironment(environment);
            b.UseContentRoot(contentRoot);
            b.UseWebRoot(webRoot);
            b.UseSetting("ConnectionStrings:DefaultConnection", $"Data Source={dbPath}");
            // UseSetting (not just ConfigureAppConfiguration): Program.cs reads some values eagerly while
            // wiring services, before late-added configuration sources are applied.
            foreach (var (key, value) in settings ?? new Dictionary<string, string?>())
                b.UseSetting(key, value);
            b.ConfigureAppConfiguration(c => c.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:DefaultConnection"] = $"Data Source={dbPath}",
            }));
            b.ConfigureServices(services =>
            {
                // Authenticate via the test header, but leave challenge/forbid on the Identity cookie so
                // the real "/api returns 401, not a redirect" behaviour is what gets exercised.
                if (useTestAuth)
                {
                    services.AddAuthentication()
                        .AddScheme<AuthenticationSchemeOptions, TestAuthHandler>(TestAuthHandler.SchemeName, _ => { });
                    services.PostConfigure<AuthenticationOptions>(o =>
                        o.DefaultAuthenticateScheme = TestAuthHandler.SchemeName);
                }

                if (!runBackgroundGenerator)
                {
                    foreach (var d in services.Where(d => d.ImplementationType == typeof(Features.Budgeting.Services.RecurringTransactionGenerator)).ToList())
                        services.Remove(d);
                }

                services.AddSingleton<IStartupFilter, ProbeStartupFilter>();
                configureServices?.Invoke(services);
            });
        });

        if (createSchema)
        {
            using var scope = _factory.Services.CreateScope();
            scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.Migrate();
        }
    }

    public IServiceProvider Services => _factory.Services;

    /// <summary>A cookie-handling client signed in as <paramref name="userId"/>, or anonymous when null.
    /// No X-CSRF-TOKEN header is set; use <see cref="GetCsrfTokenAsync"/>.</summary>
    public Task<HttpClient> CreateClientAsync(string? userId, bool https = false)
    {
        var client = _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            BaseAddress = new Uri(https ? "https://localhost" : "http://localhost"),
        });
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

    public async Task<T> QueryAsync<T>(Func<AppDbContext, Task<T>> query)
    {
        var factory = _factory.Services.GetRequiredService<IDbContextFactory<AppDbContext>>();
        await using var db = await factory.CreateDbContextAsync();
        return await query(db);
    }

    /// <summary>A client authenticated as <paramref name="userId"/> with a valid X-CSRF-TOKEN default header.</summary>
    public async Task<HttpClient> ClientForAsync(string userId)
    {
        var client = await CreateClientAsync(userId);
        client.DefaultRequestHeaders.Add("X-CSRF-TOKEN", await GetCsrfTokenAsync(client));
        return client;
    }

    /// <summary>A client authenticated as <paramref name="userId"/> without the antiforgery header.</summary>
    public HttpClient RawClientFor(string userId) => CreateClientAsync(userId).GetAwaiter().GetResult();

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
