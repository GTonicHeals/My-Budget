using Microsoft.EntityFrameworkCore;
using MyBudget.Common;
using MyBudget.Data;
using MyBudget.Features.Budgeting.Domain;
using MyBudget.Features.Budgeting.Services;
using MyBudget.Features.Savings.Domain;
using MyBudget.Features.Savings.Dtos;

namespace MyBudget.Features.Savings.Services;

/// <summary>
/// Moves funds atomically, either between two savings goals or from Checking into a goal. Both goals must be
/// the caller's own and active (an archived goal is neither a source nor a destination). Every operation runs
/// in an explicit transaction, so the debit and credit commit or roll back together. Domain failures
/// (insufficient funds, unknown or archived goal, bad amount) surface as <see cref="TransferException"/>;
/// a stale balance surfaces as <see cref="DbUpdateConcurrencyException"/>.
/// </summary>
public interface ITransferService
{
    Task ExecuteSavingsTransferAsync(string userId, int fromAccountId, int toAccountId, decimal amount,
        DateOnly date, string? memo = null, CancellationToken ct = default);

    /// <summary>The spendable Checking balance (minor units) the user can allocate from.</summary>
    Task<long> GetCheckingBalanceMinorAsync(string userId, CancellationToken ct = default);

    /// <summary>
    /// Allocates from Checking into a goal, capped against the whole Checking balance. The contribution has no
    /// <see cref="SavingsContribution.SourceTransactionId"/> because the money has no paycheck provenance.
    /// </summary>
    Task AllocateFromCheckingAsync(string userId, int toAccountId, decimal amount, DateOnly date,
        string? memo = null, CancellationToken ct = default);

    /// <summary>The caller's own active goals, by name: the goals funds can be moved into.</summary>
    Task<List<TransferDestination>> GetTransferDestinationsAsync(string userId, CancellationToken ct = default);
}

public sealed class TransferService(IDbContextFactory<AppDbContext> dbFactory, TimeProvider clock, BudgetingService budgeting)
    : ITransferService
{
    public async Task ExecuteSavingsTransferAsync(string userId, int fromAccountId, int toAccountId,
        decimal amount, DateOnly date, string? memo = null, CancellationToken ct = default)
    {
        if (amount <= 0)
            throw new TransferException("Enter a positive amount to transfer.");
        if (fromAccountId == toAccountId)
            throw new TransferException("Choose two different accounts.");

        var minor = Money.ToMinor(amount);

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);

        var from = await FindActiveOwnedAsync(db, fromAccountId, userId, ct)
                   ?? throw new TransferException("Source account not found.");
        var to = await FindActiveOwnedAsync(db, toAccountId, userId, ct)
                 ?? throw new TransferException("Destination account not found.");

        if (from.CurrentBalanceMinor < minor)
            throw new TransferException($"Insufficient funds in {from.Name}. Available: {SavingsLedger.FormatMoney(from.CurrentBalanceMinor)}.");

        var now = clock.GetUtcNow();
        var note = string.IsNullOrWhiteSpace(memo) ? null : memo.Trim();

        // Dual entry inside the savings ledger: debit the source, credit the destination.
        from.CurrentBalanceMinor -= minor;
        to.CurrentBalanceMinor += minor;

        db.SavingsContributions.Add(new SavingsContribution
        {
            UserId = userId,
            SavingsAccountId = from.Id,
            AmountMinor = -minor,
            Date = date,
            Source = SavingsContributionSource.Transfer,
            CounterpartyAccountId = to.Id,
            Note = note ?? $"Transfer to {to.Name}",
            CreatedAt = now,
        });
        db.SavingsContributions.Add(new SavingsContribution
        {
            UserId = userId,
            SavingsAccountId = to.Id,
            AmountMinor = minor,
            Date = date,
            Source = SavingsContributionSource.Transfer,
            CounterpartyAccountId = from.Id,
            Note = note ?? $"Transfer from {from.Name}",
            CreatedAt = now,
        });

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    public Task<long> GetCheckingBalanceMinorAsync(string userId, CancellationToken ct = default)
        => budgeting.GetCheckingBalanceMinorAsync(userId, ct);

    public async Task AllocateFromCheckingAsync(string userId, int toAccountId, decimal amount,
        DateOnly date, string? memo = null, CancellationToken ct = default)
    {
        if (amount <= 0)
            throw new TransferException("Enter a positive amount to allocate.");

        var minor = Money.ToMinor(amount);

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var available = await budgeting.GetCheckingBalanceMinorAsync(userId, ct);
        if (minor > available)
            throw new TransferException($"Insufficient checking balance. Available: {SavingsLedger.FormatMoney(available)}.");

        await using var tx = await db.Database.BeginTransactionAsync(ct);

        var to = await FindActiveOwnedAsync(db, toAccountId, userId, ct)
                 ?? throw new TransferException("Destination account not found.");

        var now = clock.GetUtcNow();
        var note = string.IsNullOrWhiteSpace(memo) ? "Allocated from checking" : memo.Trim();

        to.CurrentBalanceMinor += minor;
        db.SavingsContributions.Add(new SavingsContribution
        {
            UserId = userId,
            SavingsAccountId = to.Id,
            AmountMinor = minor,
            Date = date,
            // IncomeAllocation is the source that draws Checking down (see
            // BudgetingService.GetNetTransfersToSavingsMinorAsync), so a Checking transfer and a paycheck
            // allocation reduce Checking identically. The null SourceTransactionId is the only difference.
            Source = SavingsContributionSource.IncomeAllocation,
            SourceTransactionId = null,
            Note = note,
            CreatedAt = now,
        });

        // Cash-side leg: a Transfer-typed ledger row (never income or spending).
        var category = await SavingsLedger.EnsureTransferCategoryAsync(db, userId, ct);
        db.Transactions.Add(new Transaction
        {
            UserId = userId,
            Category = category,
            AmountMinor = minor,
            Currency = to.Currency,
            Date = date,
            Type = TransactionType.Transfer,
            Description = $"Allocated to savings: {to.Name}",
            CreatedAt = now,
        });

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    public async Task<List<TransferDestination>> GetTransferDestinationsAsync(string userId, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var goals = await db.SavingsAccounts
            .Where(a => a.UserId == userId && !a.IsArchived)
            .OrderBy(a => a.Name)
            .ToListAsync(ct);
        return goals.Select(a => new TransferDestination(a, IsOwned: true, OwnerDisplayName: null)).ToList();
    }

    private static Task<SavingsAccount?> FindActiveOwnedAsync(AppDbContext db, int accountId, string userId, CancellationToken ct)
        => db.SavingsAccounts.FirstOrDefaultAsync(a => a.Id == accountId && a.UserId == userId && !a.IsArchived, ct);
}
