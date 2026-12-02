namespace MyBudget.Features.Budgeting.Services;

/// <summary>
/// Background worker that materialises due recurring transactions. It runs once shortly after the app
/// boots (catching up anything missed while the app was down) and then daily. The service is scoped, so
/// each pass gets a fresh DI scope. A failed pass is logged and the loop carries on to the next tick.
/// </summary>
public sealed class RecurringTransactionGenerator(
    IServiceScopeFactory scopeFactory,
    ILogger<RecurringTransactionGenerator> logger) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromHours(24);
    private static readonly TimeSpan StartupDelay = TimeSpan.FromSeconds(10);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Small delay so startup (including the migration) settles before the first pass.
        try { await Task.Delay(StartupDelay, stoppingToken); }
        catch (OperationCanceledException) { return; }

        while (!stoppingToken.IsCancellationRequested)
        {
            await RunOnceAsync(stoppingToken);

            try { await Task.Delay(Interval, stoppingToken); }
            catch (OperationCanceledException) { break; }
        }
    }

    /// <summary>One pass over every user. Returns the number of transactions created, or 0 if the pass failed.</summary>
    internal async Task<int> RunOnceAsync(CancellationToken ct)
    {
        try
        {
            using var scope = scopeFactory.CreateScope();
            var service = scope.ServiceProvider.GetRequiredService<RecurringTransactionService>();
            var created = await service.GenerateAllDueAsync(ct);
            if (created > 0)
                logger.LogInformation("Recurring transaction generator created {Count} transaction(s).", created);
            return created;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Never let a generation failure stop the loop or crash the host.
            logger.LogError(ex, "Recurring transaction generation pass failed.");
            return 0;
        }
    }
}
