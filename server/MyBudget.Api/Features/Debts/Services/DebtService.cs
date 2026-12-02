using Microsoft.EntityFrameworkCore;
using MyBudget.Common;
using MyBudget.Data;
using MyBudget.Features.Budgeting.Domain;
using MyBudget.Features.Debts.Domain;
using MyBudget.Features.Debts.Dtos;
using MyBudget.Features.Sharing.Domain;
using MyBudget.Features.Sharing.Services;

namespace MyBudget.Features.Debts.Services;

/// <summary>
/// The caller's liabilities (their own plus debts shared with them) and each debt's payment ledger, a "negative
/// savings goal". A debt's owner is <see cref="Debt.UserId"/>; anyone else needs a <see cref="DebtMember"/> row.
/// A Viewer reads; an Editor also pays and corrects payments; only the owner renames, re-baselines, reconciles
/// and archives. Access is checked on every call, so a revoked or demoted member is refused on the very next
/// request. Recording a payment lowers the denormalised <see cref="Debt.CurrentBalanceMinor"/>, appends a
/// <see cref="DebtPayment"/> row and mirrors the cash movement into the payer's budgeting ledger (the joint
/// ledger for a joint partner) as a Transfer-typed transaction, all in one SaveChanges so they cannot drift. The balance is an EF concurrency token: a stale writer throws <see cref="DbUpdateConcurrencyException"/>
/// instead of losing an update. A short-lived context is created per operation.
/// </summary>
public sealed class DebtService(IDbContextFactory<AppDbContext> dbFactory, TimeProvider clock)
{
    public const string PaymentCategoryName = DebtLedger.PaymentCategoryName;

    /// <summary>Debts the user owns or is a member of (any role).</summary>
    private static IQueryable<Debt> Accessible(AppDbContext db, string userId) =>
        db.Debts.Where(d => d.UserId == userId || db.DebtMembers.Any(m => m.DebtId == d.Id && m.UserId == userId));

    /// <summary>Debts the user may pay: their own, or ones where they are an Editor (or Owner) member.</summary>
    private static IQueryable<Debt> Payable(AppDbContext db, string userId) =>
        db.Debts.Where(d => d.UserId == userId
            || db.DebtMembers.Any(m => m.DebtId == d.Id && m.UserId == userId
                && (m.Role == DebtRole.Editor || m.Role == DebtRole.Owner)));

    public Task<List<DebtSummary>> GetDebtsAsync(string userId, CancellationToken ct = default)
        => ListAsync(userId, archived: false, ct);

    public Task<List<DebtSummary>> GetArchivedDebtsAsync(string userId, CancellationToken ct = default)
        => ListAsync(userId, archived: true, ct);

    private async Task<List<DebtSummary>> ListAsync(string userId, bool archived, CancellationToken ct)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var debts = await Accessible(db, userId)
            .Where(d => d.IsArchived == archived)
            .OrderBy(d => d.Name)
            .ToListAsync(ct);

        var monthlyByDebt = await MonthlyAllocationsByDebtAsync(db, debts.Select(d => d.Id), ct);
        var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);

        return debts.Select(d => new DebtSummary(d)
        {
            // A debt shared with the caller is listed but not owned, so net-worth totals leave it out.
            IsOwned = d.UserId == userId,
            EstimatedPayoffDate = monthlyByDebt.TryGetValue(d.Id, out var monthly)
                ? DebtForecast.EstimatePayoffDate(d.CurrentBalanceMinor, monthly, today)
                : null,
        }).ToList();
    }

    /// <summary>
    /// The monthly-normalised total of every active recurring allocation targeting each debt (only debts with at
    /// least one allocation appear in the result). Every allocation by the debt's owner or one of its members
    /// counts, since they all draw down the same balance; a stranger's never does. It sums the configured flat
    /// amounts as the source does, so it ignores the savings-first clamp that generation applies and can be
    /// optimistic about the payoff date.
    /// </summary>
    private static async Task<Dictionary<int, long>> MonthlyAllocationsByDebtAsync(
        AppDbContext db, IEnumerable<int> debtIds, CancellationToken ct)
    {
        var ids = debtIds.ToList();
        if (ids.Count == 0)
            return [];

        var rows = await db.RecurringTransactions
            .Where(r => r.IsActive && r.DebtId != null && ids.Contains(r.DebtId.Value)
                        && r.DebtAllocationAmountMinor != null && r.DebtAllocationAmountMinor > 0
                        && (db.Debts.Any(d => d.Id == r.DebtId && d.UserId == r.UserId)
                            || db.DebtMembers.Any(m => m.DebtId == r.DebtId && m.UserId == r.UserId)))
            .Select(r => new { DebtId = r.DebtId!.Value, Amount = r.DebtAllocationAmountMinor!.Value, r.Frequency })
            .ToListAsync(ct);

        return rows
            .GroupBy(r => r.DebtId)
            .ToDictionary(g => g.Key, g => DebtForecast.MonthlyAllocationMinor(g.Select(r => (r.Amount, r.Frequency))));
    }

    /// <summary>True when the caller owns the debt or is a member of it (archived or not).</summary>
    public async Task<bool> HasAccessAsync(string userId, int id, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await Accessible(db, userId).AnyAsync(d => d.Id == id, ct);
    }

    /// <summary>True when the debt is archived and the caller owns it or is a member.</summary>
    public async Task<bool> IsArchivedAsync(string userId, int id, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await Accessible(db, userId).AnyAsync(d => d.Id == id && d.IsArchived, ct);
    }

    /// <summary>
    /// The debt's payments, newest first, including rows other members filed; empty when the debt is missing or
    /// the caller is neither its owner nor a member.
    /// </summary>
    public async Task<List<DebtPayment>> GetPaymentsAsync(string userId, int debtId, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        if (!await Accessible(db, userId).AnyAsync(d => d.Id == debtId, ct))
            return [];

        return await db.DebtPayments
            .Where(p => p.DebtId == debtId)
            .OrderByDescending(p => p.Date)
            .ThenByDescending(p => p.Id)
            .ToListAsync(ct);
    }

    public async Task<Debt> CreateDebtAsync(string userId, DebtInput input, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var principal = Money.ToMinor(input.OriginalPrincipal);
        // A fresh loan starts owing the full principal; a seeded one can specify a lower balance.
        var balance = input.CurrentBalance is { } cb ? Money.ToMinor(cb) : principal;
        var debt = new Debt
        {
            UserId = userId,
            Name = input.Name.Trim(),
            OriginalPrincipalMinor = principal,
            CurrentBalanceMinor = Math.Clamp(balance, 0, principal == 0 ? Math.Max(balance, 0) : principal),
            Currency = input.Currency,
            CreatedAt = clock.GetUtcNow(),
        };
        db.Debts.Add(debt);
        await db.SaveChangesAsync(ct);
        return debt;
    }

    public async Task<bool> UpdateDebtAsync(string userId, int id, DebtInput input, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var debt = await db.Debts.FirstOrDefaultAsync(d => d.Id == id && d.UserId == userId, ct);
        if (debt is null)
            return false;

        debt.Name = input.Name.Trim();
        debt.OriginalPrincipalMinor = Money.ToMinor(input.OriginalPrincipal);
        if (input.CurrentBalance is { } cb)
            debt.CurrentBalanceMinor = Math.Max(0, Money.ToMinor(cb));
        debt.Currency = input.Currency;
        await db.SaveChangesAsync(ct);
        return true;
    }

    public Task<bool> ArchiveDebtAsync(string userId, int id, CancellationToken ct = default)
        => SetArchivedAsync(userId, id, archived: true, ct);

    public Task<bool> RestoreDebtAsync(string userId, int id, CancellationToken ct = default)
        => SetArchivedAsync(userId, id, archived: false, ct);

    private async Task<bool> SetArchivedAsync(string userId, int id, bool archived, CancellationToken ct)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var debt = await db.Debts.FirstOrDefaultAsync(d => d.Id == id && d.UserId == userId, ct);
        if (debt is null)
            return false;
        debt.IsArchived = archived;
        await db.SaveChangesAsync(ct);
        return true;
    }

    /// <summary>
    /// Records a manual payment and mirrors it into the payer's budgeting ledger. The payment is clamped to the
    /// remaining balance (a debt cannot be overpaid below zero) and the whole change commits atomically. Returns
    /// false when the amount is non-positive, the caller can't pay the debt (not theirs, not shared with them, or
    /// shared as Viewer), it is archived, or it is already paid off.
    /// </summary>
    public async Task<bool> RecordPaymentAsync(
        string userId, int debtId, decimal amount, DateOnly date, string? note = null, CancellationToken ct = default)
    {
        if (amount <= 0)
            return false;

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var debt = await Payable(db, userId).FirstOrDefaultAsync(d => d.Id == debtId, ct);
        if (debt is null || debt.IsArchived || debt.CurrentBalanceMinor <= 0)
            return false;

        var payMinor = Math.Min(Money.ToMinor(amount), debt.CurrentBalanceMinor);
        if (payMinor <= 0)
            return false;
        var now = clock.GetUtcNow();

        db.DebtPayments.Add(new DebtPayment
        {
            UserId = userId,
            DebtId = debtId,
            AmountMinor = payMinor,
            Date = date,
            Source = DebtPaymentSource.Manual,
            Note = note,
            CreatedAt = now,
        });
        debt.CurrentBalanceMinor -= payMinor;

        // Mirror the cash movement as a Transfer-typed row (never income or spending). The category goes in by
        // navigation, so a brand-new category and this row are inserted together in the one SaveChanges.
        var ledger = await JointLedger.ResolveLedgerAsync(db, userId, ct);
        var category = await DebtLedger.EnsurePaymentCategoryAsync(db, ledger, ct);
        db.Transactions.Add(new Transaction
        {
            UserId = ledger,
            CreatedByUserId = ledger == userId ? null : userId,
            Category = category,
            AmountMinor = payMinor,
            Currency = debt.Currency,
            Date = date,
            Type = TransactionType.Transfer,
            Description = MirrorDescription(debt.Name),
            CreatedAt = now,
        });

        await db.SaveChangesAsync(ct);
        return true;
    }

    /// <summary>
    /// Edits a manual payment in place. The balance is recomputed (the old payment is backed out, then the new
    /// amount re-applied, clamped so the balance cannot go negative) and the informational mirror row is
    /// re-pointed best-effort. Only <see cref="DebtPaymentSource.Manual"/> rows are editable. Access mirrors
    /// <see cref="RecordPaymentAsync"/>: the owner or an Editor member, who may correct any manual payment on the
    /// debt. Returns false for a non-positive amount, a missing or locked payment, or no write access. Atomic.
    /// </summary>
    public async Task<bool> UpdatePaymentAsync(string userId, int paymentId, decimal amount,
        DateOnly date, string? note = null, CancellationToken ct = default)
    {
        if (amount <= 0)
            return false;

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var payment = await db.DebtPayments.FirstOrDefaultAsync(p => p.Id == paymentId, ct);
        if (payment is null || payment.Source != DebtPaymentSource.Manual)
            return false;

        var debt = await Payable(db, userId).FirstOrDefaultAsync(d => d.Id == payment.DebtId, ct);
        if (debt is null)
            return false;

        await using var tx = await db.Database.BeginTransactionAsync(ct);

        var oldMinor = payment.AmountMinor;
        var balanceBefore = debt.CurrentBalanceMinor + oldMinor;
        var newMinor = Math.Min(Money.ToMinor(amount), balanceBefore);
        if (newMinor <= 0)
            return false;
        debt.CurrentBalanceMinor = balanceBefore - newMinor;

        // Re-point the mirror row by the convention RecordPaymentAsync wrote (the payer's own ledger, or a joint
        // ledger stamped with the payer as creator); skip silently if it can't be found.
        var description = MirrorDescription(debt.Name);
        var mirror = await db.Transactions.FirstOrDefaultAsync(
            t => ((t.UserId == payment.UserId && t.CreatedByUserId == null) || t.CreatedByUserId == payment.UserId)
                 && t.Type == TransactionType.Transfer
                 && t.Category.Name == DebtLedger.PaymentCategoryName
                 && t.Date == payment.Date
                 && t.AmountMinor == oldMinor
                 && t.Description == description,
            ct);
        if (mirror is not null)
        {
            mirror.AmountMinor = newMinor;
            mirror.Date = date;
        }

        payment.AmountMinor = newMinor;
        payment.Date = date;
        payment.Note = note;

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return true;
    }

    /// <summary>
    /// Brings the stored balance in line with a real-world figure (for example a statement) by setting it and
    /// recording a signed <see cref="DebtPaymentSource.Reconciliation"/> row for the variance: positive when the
    /// balance fell, negative when it rose. No cash moves, so no mirror row is posted. A negative figure is
    /// clamped to zero. A zero variance is a no-op that still returns true. Owner only (re-baselining is an owner
    /// action, like <see cref="UpdateDebtAsync"/>). Atomic.
    /// </summary>
    public async Task<bool> ReconcileAsync(string userId, int debtId, decimal actualBalance,
        DateOnly date, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var debt = await db.Debts.FirstOrDefaultAsync(d => d.Id == debtId && d.UserId == userId, ct);
        if (debt is null)
            return false;

        var target = Math.Max(0, Money.ToMinor(actualBalance));
        var reductionMinor = debt.CurrentBalanceMinor - target;
        if (reductionMinor == 0)
            return true;

        db.DebtPayments.Add(new DebtPayment
        {
            UserId = userId,
            DebtId = debtId,
            AmountMinor = reductionMinor,
            Date = date,
            Source = DebtPaymentSource.Reconciliation,
            Note = "Reconciliation true-up",
            CreatedAt = clock.GetUtcNow(),
        });
        debt.CurrentBalanceMinor = target;

        await db.SaveChangesAsync(ct);
        return true;
    }

    private static string MirrorDescription(string debtName) => $"Payment to debt: {debtName}";
}
