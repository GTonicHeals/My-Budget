using Microsoft.Extensions.Logging.Abstractions;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using MyBudget.Data;
using MyBudget.Features.Budgeting.Domain;
using MyBudget.Features.Budgeting.Dtos;
using MyBudget.Features.Budgeting.Services;
using MyBudget.Tests.Infrastructure;

namespace MyBudget.Tests.Budgeting;

/// <summary>The background pass and the best-effort on-read generation, against real SQLite.</summary>
public class RecurringGeneratorTests(SqliteInMemoryFixture fx) : IClassFixture<SqliteInMemoryFixture>
{
    private static readonly DateTimeOffset Now = new(2027, 1, 31, 9, 0, 0, TimeSpan.Zero);
    private static DateOnly D(int y, int m, int d) => new(y, m, d);

    private async Task<int> SeedAsync(string userId, string? timeZone = null)
    {
        await using var ctx = fx.NewContext();
        var user = TestData.User(userId);
        user.TimeZone = timeZone;
        ctx.Users.Add(user);
        var category = new Category { UserId = userId, Name = "Cat", Kind = CategoryKind.Income };
        ctx.Categories.Add(category);
        await ctx.SaveChangesAsync();
        return category.Id;
    }

    private static RecurringTransactionInput Weekly(int cat, DateOnly start) =>
        new(cat, 10m, RecurrenceFrequency.Weekly, start);

    private RecurringTransactionGenerator GeneratorOver(
        IDbContextFactory<AppDbContext> factory, ILogger<RecurringTransactionGenerator> logger, DateTimeOffset? now = null)
    {
        var services = new ServiceCollection()
            .AddSingleton<TimeProvider>(new FixedTimeProvider(now ?? Now))
            .AddSingleton(factory)
            .AddLogging()
            .AddScoped<RecurringTransactionService>()
            .BuildServiceProvider();
        return new RecurringTransactionGenerator(services.GetRequiredService<IServiceScopeFactory>(), logger);
    }

    [Fact]
    public async Task RunOnce_generates_due_items_across_users()
    {
        var catA = await SeedAsync("rg-a");
        var catB = await SeedAsync("rg-b");
        var svc = new RecurringTransactionService(fx, new FixedTimeProvider(Now), NullLogger<RecurringTransactionService>.Instance);
        await svc.AddAsync("rg-a", Weekly(catA, D(2027, 1, 17))); // Jan 17, 24, 31
        await svc.AddAsync("rg-b", Weekly(catB, D(2027, 1, 24))); // Jan 24, 31

        var created = await GeneratorOver(fx, new ListLogger<RecurringTransactionGenerator>()).RunOnceAsync(default);

        created.Should().BeGreaterThanOrEqualTo(5);
        await using var ctx = fx.NewContext();
        (await ctx.Transactions.CountAsync(t => t.UserId == "rg-a")).Should().Be(3);
        (await ctx.Transactions.CountAsync(t => t.UserId == "rg-b")).Should().Be(2);
    }

    [Fact]
    public async Task RunOnce_posts_each_users_items_by_their_own_calendar_date()
    {
        // Noon UTC on Jan 31 is already Feb 1 on Kiritimati (UTC+14) but still Jan 31 in Honolulu and UTC.
        var noon = new DateTimeOffset(2027, 1, 31, 12, 0, 0, TimeSpan.Zero);
        var ahead = await SeedAsync("rg-tz-ahead", "Pacific/Kiritimati");
        var behind = await SeedAsync("rg-tz-behind", "Pacific/Honolulu");
        var utc = await SeedAsync("rg-tz-utc");
        var svc = new RecurringTransactionService(fx, new FixedTimeProvider(noon), NullLogger<RecurringTransactionService>.Instance);
        await svc.AddAsync("rg-tz-ahead", Weekly(ahead, D(2027, 2, 1)));
        await svc.AddAsync("rg-tz-behind", Weekly(behind, D(2027, 2, 1)));
        await svc.AddAsync("rg-tz-utc", Weekly(utc, D(2027, 2, 1)));

        await GeneratorOver(fx, new ListLogger<RecurringTransactionGenerator>(), noon).RunOnceAsync(default);

        await using var ctx = fx.NewContext();
        (await ctx.Transactions.CountAsync(t => t.UserId == "rg-tz-ahead")).Should().Be(1);
        (await ctx.Transactions.CountAsync(t => t.UserId == "rg-tz-behind")).Should().Be(0);
        (await ctx.Transactions.CountAsync(t => t.UserId == "rg-tz-utc")).Should().Be(0);
    }

    [Fact]
    public async Task RunOnce_after_a_user_read_does_not_duplicate()
    {
        var cat = await SeedAsync("rg-dup");
        var svc = new RecurringTransactionService(fx, new FixedTimeProvider(Now), NullLogger<RecurringTransactionService>.Instance);
        await svc.AddAsync("rg-dup", Weekly(cat, D(2027, 1, 17)));

        await GeneratorOver(fx, new ListLogger<RecurringTransactionGenerator>()).RunOnceAsync(default);
        (await svc.GenerateDueForUserAsync("rg-dup")).Should().Be(0);
        await GeneratorOver(fx, new ListLogger<RecurringTransactionGenerator>()).RunOnceAsync(default);

        await using var ctx = fx.NewContext();
        (await ctx.Transactions.CountAsync(t => t.UserId == "rg-dup")).Should().Be(3);
    }

    // Note: the rival's full save runs inside SavingChangesAsync, which relies on EF beginning the pass's own
    // transaction only after that hook returns, so the rival can use the shared in-memory connection first.
    // Deterministic overlap: the background pass reads the due items, and just before it saves, a per-user
    // read (the rival) generates and commits the same occurrences. The background pass hits the NextDueDate
    // concurrency token, retries and finds nothing left, so each occurrence exists exactly once.
    [Fact]
    public async Task Background_pass_overlapping_a_user_read_does_not_duplicate()
    {
        const string user = "rg-overlap";
        var cat = await SeedAsync(user);
        var clock = new FixedTimeProvider(Now);
        var plain = new RecurringTransactionService(fx, clock, NullLogger<RecurringTransactionService>.Instance);
        await plain.AddAsync(user, Weekly(cat, D(2027, 1, 17))); // due Jan 17, 24, 31

        var rival = new RunRivalBeforeSave(() => plain.TryGenerateDueForUserAsync(user));
        var generator = GeneratorOver(new InterceptingFactory(fx, rival), new ListLogger<RecurringTransactionGenerator>());

        var createdByBackground = await generator.RunOnceAsync(default);

        rival.Ran.Should().BeTrue("the user read must commit between the pass's read and its save");
        rival.Result.Should().Be(3);
        createdByBackground.Should().Be(0, "the background pass lost the race and its retry found nothing due");
        await using var ctx = fx.NewContext();
        var dates = await ctx.Transactions.Where(t => t.UserId == user).OrderBy(t => t.Date).Select(t => t.Date).ToListAsync();
        dates.Should().Equal(D(2027, 1, 17), D(2027, 1, 24), D(2027, 1, 31));
        (await ctx.RecurringTransactions.SingleAsync(r => r.UserId == user)).NextDueDate.Should().Be(D(2027, 2, 7));
    }

    [Fact]
    public async Task One_users_bad_row_does_not_stop_other_users_generating()
    {
        var catA = await SeedAsync("rg-bad");
        var catB = await SeedAsync("rg-good");
        var plain = new RecurringTransactionService(fx, new FixedTimeProvider(Now), NullLogger<RecurringTransactionService>.Instance);
        await plain.AddAsync("rg-good", Weekly(catB, D(2027, 1, 24))); // Jan 24, 31
        await using (var ctx = fx.NewContext())
            await ctx.Database.ExecuteSqlRawAsync(
                "INSERT INTO RecurringTransactions (UserId, CategoryId, AmountMinor, Currency, Frequency, StartDate, NextDueDate, IsActive, CreatedAt) " +
                $"VALUES ('rg-bad', {catA}, 1000, 'CAD', 9, '2027-01-24', '2027-01-24', 1, '2027-01-01 00:00:00')");
        var logger = new ListLogger<RecurringTransactionService>();
        var svc = new RecurringTransactionService(fx, new FixedTimeProvider(Now), logger);

        var created = await svc.GenerateAllDueAsync();

        created.Should().BeGreaterThanOrEqualTo(2);
        await using var check = fx.NewContext();
        (await check.Transactions.CountAsync(t => t.UserId == "rg-good")).Should().Be(2);
        (await check.Transactions.CountAsync(t => t.UserId == "rg-bad")).Should().Be(0);
        logger.Entries.Should().Contain(e => e.Level == LogLevel.Error && e.Exception is ArgumentOutOfRangeException);
    }

    [Fact]
    public async Task Pass_failure_is_logged_and_next_tick_runs()
    {
        var cat = await SeedAsync("rg-fail");
        await new RecurringTransactionService(fx, new FixedTimeProvider(Now), NullLogger<RecurringTransactionService>.Instance).AddAsync("rg-fail", Weekly(cat, D(2027, 1, 31)));
        var logger = new ListLogger<RecurringTransactionGenerator>();
        var generator = GeneratorOver(new FailsOnceFactory(fx), logger);

        (await generator.RunOnceAsync(default)).Should().Be(0);
        logger.Entries.Should().ContainSingle(e => e.Level == LogLevel.Error && e.Exception is InvalidOperationException);

        (await generator.RunOnceAsync(default)).Should().BeGreaterThanOrEqualTo(1);
        await using var ctx = fx.NewContext();
        (await ctx.Transactions.CountAsync(t => t.UserId == "rg-fail")).Should().Be(1);
    }

    [Fact]
    public async Task Cancellation_is_not_swallowed_by_a_pass()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var generator = GeneratorOver(fx, new ListLogger<RecurringTransactionGenerator>());

        var act = () => generator.RunOnceAsync(cts.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
    }

    // Every save is preceded by a rival write to the item's NextDueDate (the concurrency token), so the
    // generation pass conflicts on its first attempt and again on the retry.
    [Fact]
    public async Task Best_effort_generation_logs_and_continues_when_the_retry_also_conflicts()
    {
        const string user = "rg-besteffort";
        var cat = await SeedAsync(user);
        var plain = new RecurringTransactionService(fx, new FixedTimeProvider(Now), NullLogger<RecurringTransactionService>.Instance);
        var item = await plain.AddAsync(user, Weekly(cat, D(2027, 1, 17)));
        var logger = new ListLogger<RecurringTransactionService>();
        var racing = new RecurringTransactionService(
            new InterceptingFactory(fx, new BumpNextDueBeforeEverySave(fx, item.Id)), new FixedTimeProvider(Now), logger);

        var strict = async () => await racing.GenerateDueForUserAsync(user);
        await strict.Should().ThrowAsync<DbUpdateConcurrencyException>("the strict call surfaces a conflict that survives the retry");

        var created = await racing.TryGenerateDueForUserAsync(user);

        created.Should().Be(0);
        logger.Entries.Should().ContainSingle(e => e.Level == LogLevel.Warning && e.Exception is DbUpdateConcurrencyException);
    }

    [Fact]
    public async Task Best_effort_generation_still_propagates_other_failures()
    {
        var racing = new RecurringTransactionService(new FailsOnceFactory(fx), new FixedTimeProvider(Now), NullLogger<RecurringTransactionService>.Instance);

        var act = () => racing.TryGenerateDueForUserAsync("rg-nobody");

        await act.Should().ThrowAsync<InvalidOperationException>();
    }

    [Fact]
    public async Task The_hosted_generator_is_registered_in_the_app_but_not_in_the_test_host()
    {
        using var host = new ApiTestHost();
        host.Services.GetServices<Microsoft.Extensions.Hosting.IHostedService>()
            .Should().NotContain(s => s is RecurringTransactionGenerator);

        using var real = new ApiTestHost(runBackgroundGenerator: true);
        real.Services.GetServices<Microsoft.Extensions.Hosting.IHostedService>()
            .Should().Contain(s => s is RecurringTransactionGenerator);
    }

    private sealed class RunRivalBeforeSave(Func<Task<int>> rival) : SaveChangesInterceptor
    {
        public bool Ran { get; private set; }
        public int Result { get; private set; }

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken ct = default)
        {
            if (!Ran)
            {
                Ran = true;
                Result = await rival();
            }
            return result;
        }
    }

    private sealed class FailsOnceFactory(SqliteInMemoryFixture inner) : IDbContextFactory<AppDbContext>
    {
        private int _calls;
        public AppDbContext CreateDbContext() =>
            Interlocked.Increment(ref _calls) == 1 ? throw new InvalidOperationException("boom") : inner.CreateDbContext();
    }

    private sealed class InterceptingFactory(SqliteInMemoryFixture inner, IInterceptor interceptor) : IDbContextFactory<AppDbContext>
    {
        public AppDbContext CreateDbContext() => inner.CreateDbContext(interceptor);
    }

    private sealed class BumpNextDueBeforeEverySave(SqliteInMemoryFixture fx, int itemId) : SaveChangesInterceptor
    {
        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken ct = default)
        {
            await using var rival = fx.NewContext();
            var row = await rival.RecurringTransactions.SingleAsync(r => r.Id == itemId, ct);
            row.NextDueDate = row.NextDueDate.AddDays(-1); // still due, but the token no longer matches
            await rival.SaveChangesAsync(ct);
            return result;
        }
    }

    internal sealed class ListLogger<T> : ILogger<T>
    {
        public List<(LogLevel Level, Exception? Exception)> Entries { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Entries.Add((logLevel, exception));
    }
}
