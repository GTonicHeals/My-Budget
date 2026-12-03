using Microsoft.EntityFrameworkCore;
using MyBudget.Common;
using MyBudget.Data;
using MyBudget.Features.Budgeting.Domain;
using MyBudget.Features.Budgeting.Services;
using MyBudget.Features.Savings.Domain;
using MyBudget.Features.Savings.Dtos;
using MyBudget.Features.Sharing.Domain;
using MyBudget.Features.Sharing.Services;

namespace MyBudget.Features.Savings.Services;

/// <summary>
/// The caller's savings goals (their own plus goals shared with them) and each goal's contribution ledger.
/// A goal's owner is <see cref="SavingsAccount.UserId"/>; anyone else needs a <see cref="SavingsAccountMember"/>
/// row. A Viewer reads; an Editor also adjusts, edits contributions and reconciles; only the owner renames,
/// archives and deletes. Access is checked on every call, so a revoked or demoted member is refused on the very
/// next request. Manual deposits and withdrawals also record a matching transfer in the acting user's budgeting
/// ledger (the joint ledger when they are a joint partner), under an auto-created "Savings Transfer" category,
/// so cash movements stay visible there. Every mutation updates a goal's denormalised
/// <see cref="SavingsAccount.CurrentBalanceMinor"/> and its contribution row in one SaveChanges (one
/// transaction), so they cannot drift. The balance is an EF concurrency token: a stale writer throws
/// <see cref="DbUpdateConcurrencyException"/> instead of losing an update. A short-lived context is created
/// per operation.
/// </summary>
public sealed class SavingsService(IDbContextFactory<AppDbContext> dbFactory, TimeProvider clock)
{
    public const string TransferCategoryName = SavingsLedger.TransferCategoryName;

    /// <summary>Goals the user owns or is a member of (any role).</summary>
    private static IQueryable<SavingsAccount> Accessible(AppDbContext db, string userId) =>
        db.SavingsAccounts.Where(a => a.UserId == userId
            || db.SavingsAccountMembers.Any(m => m.SavingsAccountId == a.Id && m.UserId == userId));

    /// <summary>Goals the user may change: their own, or ones where they are an Editor (or Owner) member.</summary>
    internal static IQueryable<SavingsAccount> Writable(AppDbContext db, string userId) =>
        db.SavingsAccounts.Where(a => a.UserId == userId
            || db.SavingsAccountMembers.Any(m => m.SavingsAccountId == a.Id && m.UserId == userId
                && (m.Role == SavingsAccountRole.Editor || m.Role == SavingsAccountRole.Owner)));

    public Task<List<SavingsAccountSummary>> GetAccountsAsync(string userId, CancellationToken ct = default)
        => ListAsync(userId, archived: false, ct);

    /// <summary>Archived goals only, for the "Show archived" section.</summary>
    public Task<List<SavingsAccountSummary>> GetArchivedAccountsAsync(string userId, CancellationToken ct = default)
        => ListAsync(userId, archived: true, ct);

    private async Task<List<SavingsAccountSummary>> ListAsync(string userId, bool archived, CancellationToken ct)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var goals = await Accessible(db, userId)
            .Where(a => a.IsArchived == archived)
            .OrderBy(a => a.Name)
            .ToListAsync(ct);
        // A goal shared with the caller is listed but not owned, so net-worth totals leave it out.
        return goals.Select(a => new SavingsAccountSummary(a) { IsOwned = a.UserId == userId }).ToList();
    }

    /// <summary>
    /// The goal's activity, newest first, including rows other members filed; empty when the goal is missing or
    /// the caller is neither its owner nor a member.
    /// </summary>
    public async Task<List<SavingsContribution>> GetContributionsAsync(string userId, int accountId, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        if (!await Accessible(db, userId).AnyAsync(a => a.Id == accountId, ct))
            return [];

        return await db.SavingsContributions
            .Where(c => c.SavingsAccountId == accountId)
            .OrderByDescending(c => c.Date)
            .ThenByDescending(c => c.Id)
            .ToListAsync(ct);
    }

    /// <summary>True when the caller owns the goal or is a member of it (archived or not).</summary>
    public async Task<bool> HasAccessAsync(string userId, int id, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await Accessible(db, userId).AnyAsync(a => a.Id == id, ct);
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

    /// <summary>Owner only: a member, whatever their role, gets false.</summary>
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

    /// <summary>True when the goal is archived and the caller owns it or is a member.</summary>
    public async Task<bool> IsArchivedAsync(string userId, int id, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await Accessible(db, userId).AnyAsync(a => a.Id == id && a.IsArchived, ct);
    }

    /// <summary>
    /// Permanently removes a goal (owner only), its contribution trail and the owner's matching mirror rows in
    /// the budgeting ledger. Only an archived goal is eligible, so the user has had a chance to reconsider.
    /// Mirror rows are matched by the "Savings Transfer" category plus a description ending ": {goal name}", the
    /// format <see cref="AdjustAsync"/> and the Checking transfer write; only the owner's own rows go (theirs
    /// directly, or in a joint ledger stamped with them as creator), never another user's identical-looking
    /// row. Checking is derived from the goal's IncomeAllocation contributions, so deleting them would move
    /// the Checking of every ledger they were drawn from by that sum rather than by what the goal still holds.
    /// A Standard variance row per affected ledger makes Checking move by exactly the goal's remaining balance,
    /// returned to the Checking the owner draws on now (their own ledger, or the joint ledger while they are an Active
    /// partner): an empty goal changes nothing. Everything happens in one transaction.
    /// </summary>
    public async Task<bool> DeleteAccountAsync(string userId, int id, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var goal = await db.SavingsAccounts.FirstOrDefaultAsync(a => a.Id == id && a.UserId == userId, ct);
        if (goal is null || !goal.IsArchived)
            return false;

        await using var tx = await db.Database.BeginTransactionAsync(ct);

        var contributions = await db.SavingsContributions.Where(c => c.SavingsAccountId == id).ToListAsync(ct);
        // The Checking each allocation drew on: the joint ledger it was stamped with, else its filer's own.
        var allocatedByLedger = contributions
            .Where(c => c.Source == SavingsContributionSource.IncomeAllocation)
            .GroupBy(c => c.LedgerUserId ?? c.UserId)
            .ToDictionary(g => g.Key, g => g.Sum(c => c.AmountMinor));
        db.SavingsContributions.RemoveRange(contributions);

        // Removing the allocations raises each ledger's Checking by what it funded; only the balance should
        // return, and to the Checking the owner draws on now (the joint ledger while they are an Active partner).
        var home = await JointLedger.ResolveLedgerAsync(db, userId, ct);
        var now = clock.GetUtcNow();
        foreach (var ledgerUser in allocatedByLedger.Keys.Append(home).Distinct())
        {
            var variance = (ledgerUser == home ? goal.CurrentBalanceMinor : 0) - allocatedByLedger.GetValueOrDefault(ledgerUser);
            var today = await UserCalendar.TodayAsync(db, clock, ledgerUser, ct);
            await TransactionService.AddReconciliationVarianceAsync(db, ledgerUser, variance, today, now, ct, userId);
        }

        var suffix = ": " + goal.Name;
        db.Transactions.RemoveRange(await db.Transactions
            .Where(t => ((t.UserId == userId && t.CreatedByUserId == null) || t.CreatedByUserId == userId)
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
    /// Records a manual deposit or withdrawal and posts a matching transfer to the actor's budgeting ledger. A
    /// withdrawal larger than the balance is allowed (the balance goes negative). Returns false for a
    /// non-positive amount, or a goal the caller can't write to (not theirs, not shared with them, or shared
    /// as Viewer).
    /// </summary>
    public async Task<bool> AdjustAsync(string userId, int accountId, decimal amount, DateOnly date,
        bool isWithdrawal, string? note = null, CancellationToken ct = default)
    {
        if (amount <= 0)
            return false;

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var goal = await Writable(db, userId).FirstOrDefaultAsync(a => a.Id == accountId, ct);
        if (goal is null)
            return false;

        var minor = Money.ToMinor(amount);
        var signed = isWithdrawal ? -minor : minor;
        var now = clock.GetUtcNow();

        // Filed under the acting user, so the cash movement shows on their own books, not the owner's.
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
        var ledger = await JointLedger.ResolveLedgerAsync(db, userId, ct);
        var category = await SavingsLedger.EnsureTransferCategoryAsync(db, ledger, ct);
        db.Transactions.Add(new Transaction
        {
            UserId = ledger,
            CreatedByUserId = ledger == userId ? null : userId,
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
    /// reconciliation) stay locked, since editing them would desync the records they belong to. Access mirrors
    /// <see cref="AdjustAsync"/>: the owner or an Editor member, who may correct any manual entry on the goal.
    /// Returns false for a bad amount, a missing or locked row, or no write access. Atomic.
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

        var goal = await Writable(db, userId).FirstOrDefaultAsync(a => a.Id == contribution.SavingsAccountId, ct);
        if (goal is null)
            return false;

        await using var tx = await db.Database.BeginTransactionAsync(ct);

        var oldSigned = contribution.AmountMinor;
        var oldUnsigned = Math.Abs(oldSigned);
        var newUnsigned = Money.ToMinor(amount);
        var newSigned = isWithdrawal ? -newUnsigned : newUnsigned;

        goal.CurrentBalanceMinor += newSigned - oldSigned;

        // Re-point the mirror row by the convention AdjustAsync wrote (the filer's own ledger, or a joint
        // ledger stamped with the filer as creator); if it can't be found (an older or hand-edited row) skip
        // it, since the balance above is already correct.
        var oldDescription = MirrorDescription(oldSigned < 0, goal.Name);
        var mirror = await db.Transactions.FirstOrDefaultAsync(
            t => ((t.UserId == contribution.UserId && t.CreatedByUserId == null) || t.CreatedByUserId == contribution.UserId)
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
    /// not a Checking movement. A zero variance is a no-op that still returns true. The owner or an Editor
    /// member may reconcile (the same gate as <see cref="AdjustAsync"/>); otherwise false.
    /// </summary>
    public async Task<bool> ReconcileAsync(string userId, int accountId, decimal actualBalance,
        DateOnly date, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var goal = await Writable(db, userId).FirstOrDefaultAsync(a => a.Id == accountId, ct);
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
