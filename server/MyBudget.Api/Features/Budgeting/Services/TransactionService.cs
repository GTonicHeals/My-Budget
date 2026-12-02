using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using MyBudget.Common;
using MyBudget.Data;
using MyBudget.Features.Budgeting.Domain;
using MyBudget.Features.Budgeting.Dtos;
using MyBudget.Features.Sharing.Services;

namespace MyBudget.Features.Budgeting.Services;

/// <summary>
/// CRUD for transactions. Every operation is scoped to the supplied Budget owner's <c>userId</c> (already
/// resolved by the caller) so a caller can never read or mutate another user's rows. A fresh short-lived
/// <see cref="AppDbContext"/> is created per operation via the factory.
/// </summary>
public sealed class TransactionService(
    IDbContextFactory<AppDbContext> dbFactory, TimeProvider clock, BudgetingService budgeting)
{
    /// <summary>Income-kind category for a positive reconciliation (the bank held more than the ledger).</summary>
    public const string ReconciliationCreditCategoryName = "Reconciliation (Credit)";
    /// <summary>Expense-kind category for a negative reconciliation (the bank held less than the ledger).</summary>
    public const string ReconciliationDebitCategoryName = "Reconciliation (Debit)";
    /// <summary>Stamped on every reconciliation adjustment so the true-up rows are identifiable in the ledger.</summary>
    public const string ReconciliationDescription = "System Reconciliation True-Up";
    /// <summary>
    /// One page of the owner's ledger, filtered + sorted + paged entirely in SQL. Counts the filtered
    /// set (for the pager), then pulls only the requested page. See <see cref="TransactionQuery"/>.
    /// </summary>
    public async Task<PagedResult<Transaction>> GetPagedTransactionsAsync(
        string userId, TransactionQuery query, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);

        var filtered = ApplyFilters(db.Transactions.AsQueryable(), userId, query);
        var total = await filtered.CountAsync(ct);

        var items = await ApplyOrder(filtered, query.Sorts)
            .Include(t => t.Category)
            .Skip(query.Page * query.PageSize)
            .Take(query.PageSize)
            .ToListAsync(ct);

        return new PagedResult<Transaction>(items, total);
    }

    // Owner scope + the optional filters. Ordering/paging are applied separately.
    private static IQueryable<Transaction> ApplyFilters(
        IQueryable<Transaction> q, string userId, TransactionQuery query)
    {
        q = q.Where(t => t.UserId == userId);

        if (query.CategoryId is { } categoryId)
            q = q.Where(t => t.CategoryId == categoryId);

        if (query.Kind is { } kind)
            q = q.Where(t => t.Category.Kind == kind);

        if (query.DateFrom is { } from)
            q = q.Where(t => t.Date >= from);
        if (query.DateTo is { } to)
            q = q.Where(t => t.Date <= to);

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var term = $"%{query.Search.Trim()}%";
            q = q.Where(t =>
                (t.Description != null && EF.Functions.Like(t.Description, term))
                || (t.Merchant != null && EF.Functions.Like(t.Merchant, term)));
        }

        return q;
    }

    // Applies the requested sorts in order (tie-broken by Id for a stable page boundary). Falls back to
    // newest-first by date when none are given. Generic key helper keeps mixed key types EF-translatable.
    private static IQueryable<Transaction> ApplyOrder(
        IQueryable<Transaction> q, IReadOnlyList<TransactionSort>? sorts)
    {
        if (sorts is null || sorts.Count == 0)
            return q.OrderByDescending(t => t.Date).ThenByDescending(t => t.Id);

        IOrderedQueryable<Transaction>? ordered = null;
        foreach (var sort in sorts)
            ordered = ApplyOne(q, ordered, sort);

        return ordered!.ThenByDescending(t => t.Id);
    }

    private static IOrderedQueryable<Transaction> ApplyOne(
        IQueryable<Transaction> source, IOrderedQueryable<Transaction>? current, TransactionSort sort) => sort.Column switch
    {
        TransactionSortColumn.Amount => By(source, current, t => t.AmountMinor, sort.Descending),
        TransactionSortColumn.Category => By(source, current, t => t.Category.Name, sort.Descending),
        TransactionSortColumn.Merchant => By(source, current, t => t.Merchant, sort.Descending),
        TransactionSortColumn.Description => By(source, current, t => t.Description, sort.Descending),
        _ => By(source, current, t => t.Date, sort.Descending),
    };

    private static IOrderedQueryable<Transaction> By<TKey>(
        IQueryable<Transaction> source, IOrderedQueryable<Transaction>? current,
        Expression<Func<Transaction, TKey>> key, bool descending) =>
        current is null
            ? descending ? source.OrderByDescending(key) : source.OrderBy(key)
            : descending ? current.ThenByDescending(key) : current.ThenBy(key);

    public async Task<Transaction?> GetAsync(string userId, int id, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.Transactions
            .Include(t => t.Category)
            .FirstOrDefaultAsync(t => t.Id == id && t.UserId == userId, ct);
    }

    /// <summary>Adds a Standard transaction. Throws <see cref="TransactionException"/> on a bad amount or a category that isn't the owner's active one.</summary>
    public async Task<Transaction> AddAsync(string userId, TransactionInput input, CancellationToken ct = default)
    {
        var minor = ValidateAmount(input.Amount);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        await EnsureOwnCategoryAsync(db, userId, input.CategoryId, ct);

        var entity = new Transaction
        {
            UserId = userId,
            CategoryId = input.CategoryId,
            AmountMinor = minor,
            Currency = input.Currency,
            Date = input.Date,
            Description = input.Description,
            Merchant = input.Merchant,
            CreatedAt = clock.GetUtcNow(),
        };
        db.Transactions.Add(entity);
        await db.SaveChangesAsync(ct);
        return entity;
    }

    /// <summary>
    /// Edits a row. False when the row isn't the owner's. Throws <see cref="TransactionException"/> on a bad
    /// amount, or when the category changes to one that isn't the owner's active category.
    /// </summary>
    public async Task<bool> UpdateAsync(string userId, int id, TransactionInput input, CancellationToken ct = default)
    {
        var minor = ValidateAmount(input.Amount);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var entity = await db.Transactions.FirstOrDefaultAsync(t => t.Id == id && t.UserId == userId, ct);
        if (entity is null)
            return false;
        if (entity.CategoryId != input.CategoryId)
            await EnsureOwnCategoryAsync(db, userId, input.CategoryId, ct);

        entity.CategoryId = input.CategoryId;
        entity.AmountMinor = minor;
        entity.Currency = input.Currency;
        entity.Date = input.Date;
        entity.Description = input.Description;
        entity.Merchant = input.Merchant;
        await db.SaveChangesAsync(ct);
        return true;
    }

    /// <summary>
    /// Trues up Checking to a real bank balance by posting one variance transaction (actual minus the derived
    /// Checking balance). A positive variance is an Income-kind row, a negative one an Expense-kind row, since
    /// the category kind is what moves Checking. A zero variance posts nothing, so re-running against the same
    /// balance is a no-op. The row goes in an archived per-user reconciliation category, which keeps it out of
    /// the category pickers while it still counts toward the balance. <paramref name="actorUserId"/> (a joint
    /// partner reconciling the ledger) is stamped as the creator when it isn't the ledger user.
    /// </summary>
    public async Task<bool> ReconcileCheckingBalanceAsync(
        string userId, long actualBankBalanceMinor, DateOnly reconciliationDate, string? actorUserId = null,
        CancellationToken ct = default)
    {
        var internalMinor = await budgeting.GetCheckingBalanceMinorAsync(userId, ct);
        var varianceMinor = actualBankBalanceMinor - internalMinor;
        if (varianceMinor == 0)
            return true;

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        await AddReconciliationVarianceAsync(db, userId, varianceMinor, reconciliationDate, clock.GetUtcNow(), ct, actorUserId);
        await db.SaveChangesAsync(ct);
        return true;
    }

    /// <summary>
    /// Stages one variance transaction (not saved) that moves Checking by <paramref name="varianceMinor"/>: a
    /// positive variance is an Income-kind row, a negative one an Expense-kind row, both in the user's archived
    /// reconciliation category (found or created). Zero stages nothing.
    /// </summary>
    public static async Task AddReconciliationVarianceAsync(
        AppDbContext db, string userId, long varianceMinor, DateOnly date, DateTimeOffset createdAt, CancellationToken ct,
        string? actorUserId = null)
    {
        if (varianceMinor == 0)
            return;

        var (name, kind) = varianceMinor > 0
            ? (ReconciliationCreditCategoryName, CategoryKind.Income)
            : (ReconciliationDebitCategoryName, CategoryKind.Expense);
        var category = await db.Categories.FirstOrDefaultAsync(c => c.UserId == userId && c.Name == name && c.Kind == kind, ct);
        if (category is null)
        {
            category = new Category
            {
                UserId = userId, Name = name, Kind = kind, Icon = "balance", ColorHex = "#546E7A", IsArchived = true,
            };
            db.Categories.Add(category);
        }

        db.Transactions.Add(new Transaction
        {
            UserId = userId,
            CreatedByUserId = actorUserId is null || actorUserId == userId ? null : actorUserId,
            Category = category,
            AmountMinor = Math.Abs(varianceMinor),
            Currency = "CAD",
            Date = date,
            Type = TransactionType.Standard,
            Description = ReconciliationDescription,
            CreatedAt = createdAt,
        });
    }

    public async Task<bool> DeleteAsync(string userId, int id, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var entity = await db.Transactions.FirstOrDefaultAsync(t => t.Id == id && t.UserId == userId, ct);
        if (entity is null)
            return false;

        db.Transactions.Remove(entity);
        await db.SaveChangesAsync(ct);
        return true;
    }

    // ----- Joint budget: viewer/editor-aware ledger access over BudgetShare -----

    /// <summary>
    /// What <paramref name="callerUserId"/> may do with <paramref name="ownerUserId"/>'s ledger: the owner
    /// always Edit; a share member Edit when Editor/Owner, Read when Viewer; else None.
    /// </summary>
    public async Task<LedgerAccess> GetLedgerAccessAsync(
        string callerUserId, string ownerUserId, CancellationToken ct = default)
    {
        if (callerUserId == ownerUserId)
            return LedgerAccess.Edit;
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await LedgerAccessCheck.GetAsync(db, callerUserId, ownerUserId, ct);
    }

    /// <summary>
    /// Logs a Standard transaction into <paramref name="ownerUserId"/>'s ledger on behalf of
    /// <paramref name="loggerUserId"/>. The row is stored under the owner (so the owner's Spent and Left pick it
    /// up) with <see cref="Transaction.CreatedByUserId"/> = the logger when they aren't the owner. Null when the
    /// logger lacks Edit access; throws <see cref="TransactionException"/> on a bad amount or a category that
    /// isn't one of the owner's active categories.
    /// </summary>
    public async Task<Transaction?> AddToLedgerAsync(
        string loggerUserId, string ownerUserId, TransactionInput input, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        if (await LedgerAccessCheck.GetAsync(db, loggerUserId, ownerUserId, ct) != LedgerAccess.Edit)
            return null;
        var minor = ValidateAmount(input.Amount);
        await EnsureOwnCategoryAsync(db, ownerUserId, input.CategoryId, ct);

        var entity = new Transaction
        {
            UserId = ownerUserId,
            CreatedByUserId = loggerUserId == ownerUserId ? null : loggerUserId,
            CategoryId = input.CategoryId,
            AmountMinor = minor,
            Currency = input.Currency,
            Date = input.Date,
            Description = input.Description,
            Merchant = input.Merchant,
            CreatedAt = clock.GetUtcNow(),
        };
        db.Transactions.Add(entity);
        await db.SaveChangesAsync(ct);
        return entity;
    }

    /// <summary>
    /// One page of <paramref name="ownerUserId"/>'s ledger as seen by <paramref name="viewerUserId"/> (the
    /// owner, or any share member), each row tagged with who logged it. Null when the viewer has no access.
    /// </summary>
    public async Task<PagedResult<LedgerRow>?> GetLedgerPageAsync(
        string viewerUserId, string ownerUserId, TransactionQuery query, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        if (await LedgerAccessCheck.GetAsync(db, viewerUserId, ownerUserId, ct) == LedgerAccess.None)
            return null;

        var filtered = ApplyFilters(db.Transactions.AsQueryable(), ownerUserId, query);
        var total = await filtered.CountAsync(ct);
        var items = await ApplyOrder(filtered, query.Sorts)
            .Include(t => t.Category)
            .Skip(query.Page * query.PageSize)
            .Take(query.PageSize)
            .ToListAsync(ct);

        // Joint household: a row the ledger user logged is attributed to them (shows "You" to the ledger user,
        // their name to the partner). Non-joint ledgers keep null for the owner's own rows.
        var jointLedger = await JointLedger.FindActiveByLedgerAsync(db, ownerUserId, ct) is not null;
        // The owner's own rows (no creator, or the owner stamped as creator, as recurring generation does)
        // are attributed to them only in a joint ledger.
        string? CreatorOf(Transaction t) => t.CreatedByUserId is { } by && by != ownerUserId
            ? by
            : jointLedger ? ownerUserId : null;

        var loggerIds = items.Select(CreatorOf).Where(id => id != null && id != viewerUserId)
            .Select(id => id!).Distinct().ToList();
        var names = loggerIds.Count == 0
            ? new Dictionary<string, string?>()
            : await db.Users.Where(u => loggerIds.Contains(u.Id))
                .ToDictionaryAsync(u => u.Id, u => u.DisplayName, ct);

        string? LoggedBy(Transaction t) => CreatorOf(t) switch
        {
            null => null,
            var id when id == viewerUserId => "You",
            var id => names.TryGetValue(id, out var n) && !string.IsNullOrWhiteSpace(n) ? n.Trim() : "Partner",
        };

        return new PagedResult<LedgerRow>(items.Select(t => new LedgerRow(t, LoggedBy(t))).ToList(), total);
    }

    /// <summary>
    /// Edits a row in <paramref name="ownerUserId"/>'s ledger. Requires Edit access (owner or Editor member);
    /// false when access is missing or the row isn't in that ledger. Throws <see cref="TransactionException"/>
    /// on a bad amount, or when the category changes to one that isn't the owner's active category.
    /// <see cref="Transaction.CreatedByUserId"/> is left as is.
    /// </summary>
    public async Task<bool> UpdateInLedgerAsync(
        string editorUserId, string ownerUserId, int id, TransactionInput input, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        if (await LedgerAccessCheck.GetAsync(db, editorUserId, ownerUserId, ct) != LedgerAccess.Edit)
            return false;
        var minor = ValidateAmount(input.Amount);
        var entity = await db.Transactions.FirstOrDefaultAsync(t => t.Id == id && t.UserId == ownerUserId, ct);
        if (entity is null)
            return false;
        if (entity.CategoryId != input.CategoryId)
            await EnsureOwnCategoryAsync(db, ownerUserId, input.CategoryId, ct);

        entity.CategoryId = input.CategoryId;
        entity.AmountMinor = minor;
        entity.Currency = input.Currency;
        entity.Date = input.Date;
        entity.Description = input.Description;
        entity.Merchant = input.Merchant;
        await db.SaveChangesAsync(ct);
        return true;
    }

    /// <summary>Deletes a row from <paramref name="ownerUserId"/>'s ledger; requires Edit access.</summary>
    public async Task<bool> DeleteInLedgerAsync(
        string editorUserId, string ownerUserId, int id, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        if (await LedgerAccessCheck.GetAsync(db, editorUserId, ownerUserId, ct) != LedgerAccess.Edit)
            return false;
        var entity = await db.Transactions.FirstOrDefaultAsync(t => t.Id == id && t.UserId == ownerUserId, ct);
        if (entity is null)
            return false;
        db.Transactions.Remove(entity);
        await db.SaveChangesAsync(ct);
        return true;
    }

    /// <summary>
    /// The budget new transactions default into: null = "Mine", else an owner who still grants this user
    /// Edit access. A revoked or downgraded share reads back as null.
    /// </summary>
    public async Task<string?> GetDefaultTransactionBudgetOwnerIdAsync(string userId, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var pref = await db.Users.Where(u => u.Id == userId)
            .Select(u => u.DefaultTransactionBudgetOwnerId).FirstOrDefaultAsync(ct);
        if (pref is null || pref == userId)
            return null;
        return await LedgerAccessCheck.GetAsync(db, userId, pref, ct) == LedgerAccess.Edit ? pref : null;
    }

    /// <summary>
    /// Saves the default transaction budget. Null/self = "Mine". Another owner is accepted only when this user
    /// holds an Editor/Owner share from them (false otherwise, nothing saved).
    /// </summary>
    public async Task<bool> SetDefaultTransactionBudgetOwnerIdAsync(
        string userId, string? ownerUserId, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == userId, ct);
        if (user is null)
            return false;

        string? normalised = null;
        if (ownerUserId is not null && ownerUserId != userId)
        {
            if (await LedgerAccessCheck.GetAsync(db, userId, ownerUserId, ct) != LedgerAccess.Edit)
                return false;
            normalised = ownerUserId;
        }

        user.DefaultTransactionBudgetOwnerId = normalised;
        await db.SaveChangesAsync(ct);
        return true;
    }

    private static long ValidateAmount(decimal amount)
    {
        if (amount <= 0)
            throw new TransactionException("Amount must be positive.");
        if (!Money.TryToMinor(amount, out var minor, out var error))
            throw new TransactionException(error);
        return minor;
    }

    // A row must land in one of the owner's active categories, never another user's or an archived one.
    private static async Task EnsureOwnCategoryAsync(AppDbContext db, string userId, int categoryId, CancellationToken ct)
    {
        var ok = await db.Categories.AnyAsync(c => c.Id == categoryId && c.UserId == userId && !c.IsArchived, ct);
        if (!ok)
            throw new TransactionException("That category isn't available in this budget.");
    }
}
