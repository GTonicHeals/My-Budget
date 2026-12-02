using Microsoft.AspNetCore.Identity;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MyBudget.Data;
using MyBudget.Security;

namespace MyBudget.Tests.Infrastructure;

/// <summary>
/// EF contexts backed by a real SQLite database held in memory. The connection stays open for the
/// fixture's lifetime, since the in-memory database exists only while a connection is open. The real
/// SQLite provider (not the EF InMemory provider) is used deliberately so value converters, unique
/// indexes and integer aggregation behave for real.
/// </summary>
public sealed class SqliteInMemoryFixture : IDisposable, IDbContextFactory<AppDbContext>
{
    private readonly SqliteConnection _connection;

    /// <summary>The protector every context from this fixture encrypts vault fields with.</summary>
    public IFieldProtector Protector { get; } = new FakeFieldProtector();

    // The Identity schema version shapes the model (Version3 adds the passkeys table), so the context
    // must see the same IdentityOptions as the host or Migrate() reports pending model changes.
    private static readonly IServiceProvider _appServices = new ServiceCollection()
        .Configure<IdentityOptions>(o => o.Stores.SchemaVersion = IdentitySchemaVersions.Version3)
        .BuildServiceProvider();

    public SqliteInMemoryFixture()
    {
        _connection = new SqliteConnection("DataSource=:memory:");
        _connection.Open();

        using var ctx = NewContext();
        ctx.Database.Migrate();
    }

    /// <summary>Creates a context on the shared in-memory connection. The fixture doubles as an
    /// <see cref="IDbContextFactory{TContext}"/> so services under test behave as in production.</summary>
    public AppDbContext CreateDbContext() =>
        new(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(_connection).UseApplicationServiceProvider(_appServices).Options, Protector);

    /// <summary>A context with an EF interceptor attached, for tests that need to interleave work with a save.</summary>
    public AppDbContext CreateDbContext(Microsoft.EntityFrameworkCore.Diagnostics.IInterceptor interceptor) =>
        new(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(_connection).UseApplicationServiceProvider(_appServices).AddInterceptors(interceptor).Options, Protector);

    public AppDbContext NewContext() => CreateDbContext();

    public void Dispose() => _connection.Dispose();
}
