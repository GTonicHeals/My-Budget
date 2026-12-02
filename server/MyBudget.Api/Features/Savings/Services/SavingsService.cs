using Microsoft.EntityFrameworkCore;
using MyBudget.Common;
using MyBudget.Data;
using MyBudget.Features.Budgeting.Domain;
using MyBudget.Features.Budgeting.Services;
using MyBudget.Features.Savings.Domain;
using MyBudget.Features.Savings.Dtos;

namespace MyBudget.Features.Savings.Services;

/// <summary>
/// The caller's savings goals plus their contribution ledger. Manual deposits and withdrawals also record a
/// matching transfer in the budgeting ledger (under an auto-created "Savings Transfer" category), so cash
/// movements stay visible there. Every mutation updates a goal's denormalised
/// <see cref="SavingsAccount.CurrentBalanceMinor"/> and its contribution row in one SaveChanges (one
/// transaction), so they cannot drift. The balance is an EF concurrency token: a stale writer throws
/// <see cref="DbUpdateConcurrencyException"/> instead of losing an update. A short-lived context is created
/// per operation.
/// </summary>
public sealed class SavingsService(IDbContextFactory<AppDbContext> dbFactory, TimeProvider clock)
{
    public const string TransferCategoryName = SavingsLedger.TransferCategoryName;

    public Task<List<SavingsAccountSummary>> GetAccountsAsync(string userId, CancellationToken ct = default)
        => ListAsync(userId, archived: false, ct);

    /// <summary>Archived goals only, for the "Show archived" section.</summary>
    public Task<List<SavingsAccountSummary>> GetArchivedAccountsAsync(string userId, CancellationToken ct = default)
        => ListAsync(userId, archived: true, ct);

    private async Task<List<SavingsAccountSummary>> ListAsync(string userId, bool archived, CancellationToken ct)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var goals = await db.SavingsAccounts
            .Where(a => a.UserId == userId && a.IsArchived == archived)
            .OrderBy(a => a.Name)
            .ToListAsync(ct);
        return goals.Select(a => new SavingsAccountSummary(a)).ToList();
    }

    /// <summary>The goal's activity, newest first; empty when the goal is missing or isn't the caller's.</summary>
    public async Task<List<SavingsContribution>> GetContributionsAsync(string userId, int accountId, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        if (!await db.SavingsAccounts.AnyAsync(a => a.Id == accountId && a.UserId == userId, ct))
            return [];

        return await db.SavingsContributions
            .Where(c => c.SavingsAccountId == accountId)
            .OrderByDescending(c => c.Date)
            .ThenByDescending(c => c.Id)
            .ToListAsync(ct);
    }

    /// <summary>True when the caller owns a goal with this id (archived or not).</summary>
    public async Task<bool> OwnsAccountAsync(string userId, int id, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.SavingsAccounts.AnyAsync(a => a.Id == id && a.UserId == userId, ct);
    }

    public async Task<SavingsAccount> CreateAccountAsync(string userId, SavingsAccountInput input, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var goal = new SavingsAccount
        {
            UserId = userId,
            Name = input.Name.Trim(),
            TargetAmountMinor = input.Target is { } t ? Money.ToMinor(t) : null,
            Currency = input.Currency,
            CurrentBalanceMinor = 0,
            CreatedAt = clock.GetUtcNow(),
        };
        db.SavingsAccounts.Add(goal);
        await db.SaveChangesAsync(ct);
        return goal;
    }

    public async Task<bool> UpdateAccountAsync(string userId, int id, SavingsAccountInput input, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var goal = await db.SavingsAccounts.FirstOrDefaultAsync(a => a.Id == id && a.UserId == userId, ct);
        if (goal is null)
            return false;

        goal.Name = input.Name.Trim();
        goal.TargetAmountMinor = input.Target is { } t ? Money.ToMinor(t) : null;
        goal.Currency = input.Currency;
        await db.SaveChangesAsync(ct);
        return true;
    }

    public Task<bool> ArchiveAccountAsync(string userId, int id, CancellationToken ct = default)
        => SetArchivedAsync(userId, id, archived: true, ct);

    /// <summary>Reverses <see cref="ArchiveAccountAsync"/>: the goal returns to the active list.</summary>
    public Task<bool> RestoreAccountAsync(string userId, int id, CancellationToken ct = default)
        => SetArchivedAsync(userId, id, archived: false, ct);

    private async Task<bool> SetArchivedAsync(string userId, int id, bool archived, CancellationToken ct)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var goal = await db.SavingsAccounts.FirstOrDefaultAsync(a => a.Id == id && a.UserId == userId, ct);
        if (goal is null)
            return false;

        goal.IsArchived = archived;
        await db.SaveChangesAsync(ct);
        return true;
    }

    /// <summary>True when the caller owns an archived goal with this id.</summary>
    public async Task<bool> IsArchivedAsync(string userId, int id, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.SavingsAccounts.AnyAsync(a => a.Id == id && a.UserId == userId && a.IsArchived, ct);
    }

    /// <summary>
    /// Permanently removes a goal, its contribution trail and the matching mirror rows in the budgeting
    /// ledger. Only an archived goal is eligible, so the user has had a chance to reconsider. Mirror rows are
    /// matched by the "Savings Transfer" category plus a description ending ": {goal name}", the format
    /// <see cref="AdjustAsync"/> and the Checking transfer write. Checking is derived from the goal's
    /// IncomeAllocation contributions, so deleting them would move Checking by that sum rather than by what the
    /// goal still holds. A Standard variance row in the archived reconciliation category makes Checking move by
    /// exactly the goal's remaining balance: an empty goal changes nothing. Everything happens in one transaction.
    /// </summary>
    public async Task<bool> DeleteAccountAsync(string userId, int id, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var goal = await db.SavingsAccounts.FirstOrDefaultAsync(a => a.Id == id && a.UserId == userId, ct);
        if (goal is null || !goal.IsArchived)
            return false;

        await using var tx = await db.Database.BeginTransactionAsync(ct);

        var contributions = await db.SavingsContributions
            .Where(c => c.UserId == userId && c.SavingsAccountId == id).ToListAsync(ct);
        var allocatedMinor = contributions
            .Where(c => c.Source == SavingsContributionSource.IncomeAllocation).Sum(c => c.AmountMinor);
        db.SavingsContributions.RemoveRange(contributions);

        // Removing the allocations raises Checking by allocatedMinor; it should rise by the balance only.
        await TransactionService.AddReconciliationVarianceAsync(
            db, userId, goal.CurrentBalanceMinor - allocatedMinor, DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime),
            clock.GetUtcNow(), ct);

        var suffix = ": " + goal.Name;
        db.Transactions.RemoveRange(await db.Transactions
            .Where(t => t.UserId == userId
                        && t.Type == TransactionType.Transfer
                        && t.Category.Name == SavingsLedger.TransferCategoryName
                        && t.Description != null
                        && t.Description.EndsWith(suffix))
            .ToListAsync(ct));

        db.SavingsAccounts.Remove(goal);

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return true;
    }

    /// <summary>
    /// Records a manual deposit or withdrawal and posts a matching transfer to the budgeting ledger. A
    /// withdrawal larger than the balance is allowed (the balance goes negative). Returns false for a
    /// non-positive amount or a goal that isn't the caller's.
    /// </summary>
    public async Task<bool> AdjustAsync(string userId, int accountId, decimal amount, DateOnly date,
        bool isWithdrawal, string? note = null, CancellationToken ct = default)
    {
        if (amount <= 0)
            return false;

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var goal = await db.SavingsAccounts.FirstOrDefaultAsync(a => a.Id == accountId && a.UserId == userId, ct);
        if (goal is null)
            return false;

        var minor = Money.ToMinor(amount);
        var signed = isWithdrawal ? -minor : minor;
        var now = clock.GetUtcNow();

        db.SavingsContributions.Add(new SavingsContribution
        {
            UserId = userId,
            SavingsAccountId = accountId,
            AmountMinor = signed,
            Date = date,
            Source = SavingsContributionSource.Manual,
            Note = note,
            CreatedAt = now,
        });
        goal.CurrentBalanceMinor += signed;

        // Mirror the cash movement as a Transfer-typed row (never income or spending). The category goes in by
        // navigation, so a brand-new category and this row are inserted together in the one SaveChanges.
        var category = await SavingsLedger.EnsureTransferCategoryAsync(db, userId, ct);
        db.Transactions.Add(new Transaction
        {
            UserId = userId,
            Category = category,
            AmountMinor = minor,
            Currency = goal.Currency,
            Date = date,
            Type = TransactionType.Transfer,
            Description = MirrorDescription(isWithdrawal, goal.Name),
            CreatedAt = now,
        });

        await db.SaveChangesAsync(ct);
        return true;
    }

    /// <summary>
    /// Edits a <em>manual</em> deposit or withdrawal in place. The goal's balance moves by the signed delta
    /// (new minus old) and the informational mirror row is re-pointed best effort. Only
    /// <see cref="SavingsContributionSource.Manual"/> rows are editable: system rows (paycheck, transfer,
    /// reconciliation) stay locked, since editing them would desync the records they belong to. Returns false
    /// for a bad amount, a missing or locked row, or a goal that isn't the caller's. Atomic.
    /// </summary>
    public async Task<bool> UpdateContributionAsync(string userId, int contributionId, decimal amount,
        DateOnly date, bool isWithdrawal, string? note = null, CancellationToken ct = default)
    {
        if (amount <= 0)
            return false;

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var contribution = await db.SavingsContributions.FirstOrDefaultAsync(c => c.Id == contributionId, ct);
        if (contribution is null || contribution.Source != SavingsContributionSource.Manual)
            return false;

        var goal = await db.SavingsAccounts.FirstOrDefaultAsync(
            a => a.Id == contribution.SavingsAccountId && a.UserId == userId, ct);
        if (goal is null)
            return false;

        await using var tx = await db.Database.BeginTransactionAsync(ct);

        var oldSigned = contribution.AmountMinor;
        var oldUnsigned = Math.Abs(oldSigned);
        var newUnsigned = Money.ToMinor(amount);
        var newSigned = isWithdrawal ? -newUnsigned : newUnsigned;

        goal.CurrentBalanceMinor += newSigned - oldSigned;

        // Re-point the mirror row by the convention AdjustAsync wrote; if it can't be found (an older or
        // hand-edited row) skip it, since the balance above is already correct.
        var oldDescription = MirrorDescription(oldSigned < 0, goal.Name);
        var mirror = await db.Transactions.FirstOrDefaultAsync(
            t => t.UserId == contribution.UserId
                 && t.Type == TransactionType.Transfer
                 && t.Category.Name == SavingsLedger.TransferCategoryName
                 && t.Date == contribution.Date
                 && t.AmountMinor == oldUnsigned
                 && t.Description == oldDescription,
            ct);
        if (mirror is not null)
        {
            mirror.AmountMinor = newUnsigned;
            mirror.Date = date;
            mirror.Description = MirrorDescription(isWithdrawal, goal.Name);
        }

        contribution.AmountMinor = newSigned;
        contribution.Date = date;
        contribution.Note = note;

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return true;
    }

    private static string MirrorDescription(bool isWithdrawal, string goalName) =>
        $"{(isWithdrawal ? "Withdrawal from" : "Transfer to")} savings: {goalName}";

    /// <summary>
    /// Brings a goal's stored balance in line with a real-world figure by posting one signed
    /// <see cref="SavingsContributionSource.Reconciliation"/> row for the variance (actual minus current).
    /// A goal is never reconciled below zero: a negative figure is clamped to 0. It posts no mirror row and is
    /// not a Checking movement. A zero variance is a no-op that still returns true. Returns false when the goal
    /// isn't the caller's.
    /// </summary>
    public async Task<bool> ReconcileAsync(string userId, int accountId, decimal actualBalance,
        DateOnly date, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var goal = await db.SavingsAccounts.FirstOrDefaultAsync(a => a.Id == accountId && a.UserId == userId, ct);
        if (goal is null)
            return false;

        var target = Math.Max(0, Money.ToMinor(actualBalance));
        var variance = target - goal.CurrentBalanceMinor;
        if (variance == 0)
            return true;

        db.SavingsContributions.Add(new SavingsContribution
        {
            UserId = userId,
            SavingsAccountId = accountId,
            AmountMinor = variance,
            Date = date,
            Source = SavingsContributionSource.Reconciliation,
            Note = "Reconciliation true-up",
            CreatedAt = clock.GetUtcNow(),
        });
        goal.CurrentBalanceMinor = target;

        await db.SaveChangesAsync(ct);
        return true;
    }

    public Task<bool> DepositAsync(string userId, int accountId, decimal amount, DateOnly date, string? note = null, CancellationToken ct = default)
        => AdjustAsync(userId, accountId, amount, date, isWithdrawal: false, note, ct);

    public Task<bool> WithdrawAsync(string userId, int accountId, decimal amount, DateOnly date, string? note = null, CancellationToken ct = default)
        => AdjustAsync(userId, accountId, amount, date, isWithdrawal: true, note, ct);
}
