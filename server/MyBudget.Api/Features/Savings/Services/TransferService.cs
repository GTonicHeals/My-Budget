using Microsoft.EntityFrameworkCore;
using MyBudget.Common;
using MyBudget.Data;
using MyBudget.Features.Budgeting.Domain;
using MyBudget.Features.Budgeting.Services;
using MyBudget.Features.Savings.Domain;
using MyBudget.Features.Savings.Dtos;
using MyBudget.Features.Sharing.Services;

namespace MyBudget.Features.Savings.Services;

/// <summary>
/// Moves funds atomically, either between two savings goals or from Checking into a goal. Each goal involved
/// must be active and either the caller's own or shared with them as an Editor (a Viewer can see a goal but
/// not move money into or out of it, and an archived goal is neither a source nor a destination). Checking is
/// the caller's ledger: a joint partner draws on the joint budget's. Every operation runs in an explicit
/// transaction, so the debit and credit commit or roll back together. Domain failures (insufficient funds,
/// unknown, archived or read-only goal, bad amount) surface as <see cref="TransferException"/>; a stale balance
/// surfaces as <see cref="DbUpdateConcurrencyException"/>.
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

    /// <summary>
    /// The active goals the caller can fund, by name: their own plus goals shared with them as Editor. A shared
    /// goal carries its owner's display name so the UI can label it; Viewer-only shares are left out.
    /// </summary>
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

        var from = await FindActiveWritableAsync(db, fromAccountId, userId, ct)
                   ?? throw new TransferException("Source account not found.");
        var to = await FindActiveWritableAsync(db, toAccountId, userId, ct)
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

    public async Task<long> GetCheckingBalanceMinorAsync(string userId, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await budgeting.GetCheckingBalanceMinorAsync(await JointLedger.ResolveLedgerAsync(db, userId, ct), ct);
    }

    public async Task AllocateFromCheckingAsync(string userId, int toAccountId, decimal amount,
        DateOnly date, string? memo = null, CancellationToken ct = default)
    {
        if (amount <= 0)
            throw new TransferException("Enter a positive amount to allocate.");

        var minor = Money.ToMinor(amount);

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        // A joint partner draws on (and logs into) the ledger's Checking; `stamp` records the actor there.
        var ledger = await JointLedger.ResolveLedgerAsync(db, userId, ct);
        var stamp = ledger == userId ? null : userId;
        var available = await budgeting.GetCheckingBalanceMinorAsync(ledger, ct);
        if (minor > available)
            throw new TransferException($"Insufficient checking balance. Available: {SavingsLedger.FormatMoney(available)}.");

        await using var tx = await db.Database.BeginTransactionAsync(ct);

        var to = await FindActiveWritableAsync(db, toAccountId, userId, ct)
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
            LedgerUserId = stamp is null ? null : ledger,
            Note = note,
            CreatedAt = now,
        });

        // Cash-side leg: a Transfer-typed ledger row (never income or spending).
        var category = await SavingsLedger.EnsureTransferCategoryAsync(db, ledger, ct);
        db.Transactions.Add(new Transaction
        {
            UserId = ledger,
            CreatedByUserId = stamp,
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
        var rows = await SavingsService.Writable(db, userId)
            .Where(a => !a.IsArchived)
            .Join(db.Users, a => a.UserId, u => u.Id, (a, u) => new { Account = a, u.DisplayName, u.Email })
            .OrderBy(r => r.Account.Name)
            .ToListAsync(ct);

        return rows
            .Select(r => new TransferDestination(
                r.Account,
                IsOwned: r.Account.UserId == userId,
                OwnerDisplayName: r.Account.UserId == userId
                    ? null
                    : (string.IsNullOrWhiteSpace(r.DisplayName) ? r.Email : r.DisplayName)))
            .ToList();
    }

    // Every leg of a transfer writes (a contribution row and the running balance), so each goal must be one the
    // caller may change; a Viewer share is refused here with the same "not found" as any other goal.
    private static Task<SavingsAccount?> FindActiveWritableAsync(AppDbContext db, int accountId, string userId, CancellationToken ct)
        => SavingsService.Writable(db, userId).FirstOrDefaultAsync(a => a.Id == accountId && !a.IsArchived, ct);
}
