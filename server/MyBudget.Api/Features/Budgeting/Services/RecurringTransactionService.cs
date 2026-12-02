using Microsoft.EntityFrameworkCore;
using MyBudget.Common;
using MyBudget.Data;
using MyBudget.Features.Budgeting.Domain;
using MyBudget.Features.Budgeting.Dtos;

namespace MyBudget.Features.Budgeting.Services;

/// <summary>
/// Manages recurring transaction profiles and materialises the concrete <see cref="Transaction"/> rows
/// they are due to produce. CRUD is scoped to the caller's own <c>userId</c>; generation can run
/// per user (on demand) or across all users (the background pass). A short-lived context is created
/// per operation via the factory.
/// </summary>
public sealed class RecurringTransactionService(
    IDbContextFactory<AppDbContext> dbFactory, TimeProvider clock, ILogger<RecurringTransactionService> logger)
{
    // Defensive cap so a misconfigured profile (e.g. far-past start date) can never loop forever.
    public const int MaxCatchUpPerProfile = 500;

    private DateOnly Today => DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);

    public async Task<List<RecurringTransaction>> GetAllAsync(string userId, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.RecurringTransactions
            .Where(r => r.UserId == userId)
            .Include(r => r.Category)
            .OrderByDescending(r => r.IsActive)
            .ThenBy(r => r.NextDueDate)
            .ToListAsync(ct);
    }

    /// <summary>
    /// The next occurrence of each active recurring expense within <paramref name="days"/> days
    /// (inclusive of today), soonest first, capped at 10. One row per profile (its <c>NextDueDate</c>);
    /// income profiles are excluded.
    /// </summary>
    public async Task<List<UpcomingBillDto>> GetUpcomingBillsAsync(
        string userId, int days = 45, CancellationToken ct = default)
    {
        if (days <= 0) return [];

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var today = Today;
        var horizon = today.AddDays(days);

        var rows = await db.RecurringTransactions
            .Where(r => r.UserId == userId
                        && r.IsActive
                        && r.AmountMinor > 0
                        && r.Category.Kind == CategoryKind.Expense
                        && r.NextDueDate >= today
                        && r.NextDueDate <= horizon)
            .Include(r => r.Category)
            .OrderBy(r => r.NextDueDate)
            .Take(10)
            .ToListAsync(ct);

        return rows.Select(r => new UpcomingBillDto(
            Name: !string.IsNullOrWhiteSpace(r.Description) ? r.Description!
                : !string.IsNullOrWhiteSpace(r.Merchant) ? r.Merchant!
                : r.Category.Name,
            Category: r.Category.Name,
            Date: r.NextDueDate,
            AmountMinor: r.AmountMinor)).ToList();
    }

    /// <summary>Adds a profile. Throws <see cref="RecurringTransactionException"/> on a bad amount or a category that isn't the user's active one.</summary>
    public async Task<RecurringTransaction> AddAsync(
        string userId, RecurringTransactionInput input, CancellationToken ct = default)
    {
        var minor = ValidateAmount(input.Amount);
        ValidateFrequency(input.Frequency);
        ValidateStartDate(input.StartDate);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        await EnsureOwnCategoryAsync(db, userId, input.CategoryId, checkArchived: true, ct);

        var entity = new RecurringTransaction
        {
            UserId = userId,
            CreatedByUserId = userId,
            CategoryId = input.CategoryId,
            AmountMinor = minor,
            Currency = input.Currency,
            Description = input.Description,
            Merchant = input.Merchant,
            Frequency = input.Frequency,
            StartDate = input.StartDate,
            NextDueDate = input.StartDate, // first occurrence is due on the start date
            LastGeneratedDate = null,
            IsActive = true,
            CreatedAt = clock.GetUtcNow(),
        };
        db.RecurringTransactions.Add(entity);
        await db.SaveChangesAsync(ct);
        return entity;
    }

    /// <summary>
    /// Edits a profile. False when it isn't the user's. Throws <see cref="RecurringTransactionException"/> on a bad
    /// amount, or when the category isn't the user's own (archived is only rejected when the category changes).
    /// </summary>
    public async Task<bool> UpdateAsync(
        string userId, int id, RecurringTransactionInput input, CancellationToken ct = default)
    {
        var minor = ValidateAmount(input.Amount);
        ValidateFrequency(input.Frequency);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var entity = await db.RecurringTransactions.FirstOrDefaultAsync(r => r.Id == id && r.UserId == userId, ct);
        if (entity is null)
            return false;
        // Existing older items stay editable: the start-date limit applies only when the date changes.
        var scheduleChanged = input.StartDate != entity.StartDate || input.Frequency != entity.Frequency;
        if (input.StartDate != entity.StartDate)
            ValidateStartDate(input.StartDate);
        await EnsureOwnCategoryAsync(db, userId, input.CategoryId, checkArchived: input.CategoryId != entity.CategoryId, ct);

        entity.CategoryId = input.CategoryId;
        entity.AmountMinor = minor;
        entity.Currency = input.Currency;
        entity.Description = input.Description;
        entity.Merchant = input.Merchant;
        entity.Frequency = input.Frequency;
        entity.StartDate = input.StartDate;
        // Amount, category and description edits are future-only. A new start date or frequency re-anchors
        // the schedule: the next occurrence is the first one on the new schedule after the last generated one.
        if (scheduleChanged)
        {
            var next = input.StartDate;
            if (entity.LastGeneratedDate is { } last)
            {
                while (next <= last)
                    next = RecurringTransaction.NextAfter(next, input.Frequency, input.StartDate);
            }
            entity.NextDueDate = next;
        }
        await db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<bool> SetActiveAsync(string userId, int id, bool isActive, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var entity = await db.RecurringTransactions.FirstOrDefaultAsync(r => r.Id == id && r.UserId == userId, ct);
        if (entity is null)
            return false;

        // Resuming a paused item skips the paused period (no backfill): jump to the first occurrence on or
        // after today. Pausing, or toggling an item that is already in that state, moves no dates.
        if (isActive && !entity.IsActive)
        {
            var today = Today;
            while (entity.NextDueDate < today)
                entity.NextDueDate = RecurringTransaction.NextAfter(entity.NextDueDate, entity.Frequency, entity.StartDate);
        }
        entity.IsActive = isActive;
        await db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<bool> DeleteAsync(string userId, int id, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var entity = await db.RecurringTransactions.FirstOrDefaultAsync(r => r.Id == id && r.UserId == userId, ct);
        if (entity is null)
            return false;

        db.RecurringTransactions.Remove(entity);
        await db.SaveChangesAsync(ct);
        return true;
    }

    /// <summary>
    /// Generates any transactions due for a single user as of today. Returns the number created.
    /// Safe to call on every page load: it only writes when something is actually due.
    /// </summary>
    public Task<int> GenerateDueForUserAsync(string userId, CancellationToken ct = default) =>
        GenerateAsync(r => r.UserId == userId, ct);

    /// <summary>
    /// <see cref="GenerateDueForUserAsync"/> for request paths where generation is a courtesy: if another pass
    /// keeps winning the race (a conflict that survives the retry), log and carry on, because the next read or
    /// the background pass will catch up. Any other failure still propagates.
    /// </summary>
    public async Task<int> TryGenerateDueForUserAsync(string userId, CancellationToken ct = default)
    {
        try
        {
            return await GenerateDueForUserAsync(userId, ct);
        }
        catch (DbUpdateConcurrencyException ex)
        {
            logger.LogWarning(ex, "Recurring generation lost a race twice; skipping it for this request.");
            return 0;
        }
    }

    /// <summary>Generates any transactions due across all users as of today. Used by the background pass. Returns the number created.</summary>
    public async Task<int> GenerateAllDueAsync(CancellationToken ct = default)
    {
        string[] userIds;
        await using (var db = await dbFactory.CreateDbContextAsync(ct))
        {
            var asOf = Today;
            userIds = await db.RecurringTransactions
                .Where(r => r.IsActive && r.NextDueDate <= asOf)
                .Select(r => r.UserId)
                .Distinct()
                .ToArrayAsync(ct);
        }

        // One save (and concurrency retry) per user, so a single bad row can't block everyone else.
        var created = 0;
        foreach (var userId in userIds)
        {
            try
            {
                created += await GenerateDueForUserAsync(userId, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Recurring generation failed for user {UserId}; continuing with the next user.", userId);
            }
        }
        return created;
    }

    // NextDueDate is a concurrency token, so when another pass has already advanced an item between our read
    // and our save, our (atomic) SaveChanges writes nothing and throws. We then re-read and retry once; the
    // second read sees the advanced dates and generates only what is still due.
    private async Task<int> GenerateAsync(System.Linq.Expressions.Expression<Func<RecurringTransaction, bool>> scope, CancellationToken ct)
    {
        for (var attempt = 0; ; attempt++)
        {
            var asOf = Today;
            await using var db = await dbFactory.CreateDbContextAsync(ct);
            var due = await db.RecurringTransactions
                .Where(scope)
                .Where(r => r.IsActive && r.NextDueDate <= asOf)
                .ToListAsync(ct);

            var created = GenerateInto(db, due, asOf);
            if (created == 0)
                return 0;
            try
            {
                await db.SaveChangesAsync(ct);
                return created;
            }
            catch (DbUpdateConcurrencyException) when (attempt == 0)
            {
                // Another pass won; discard this context's work and go round once more.
            }
        }
    }

    // For each profile, emits one Standard transaction per missed step up to asOf, advancing the schedule
    // each step (catch-up). Mutates tracked entities; the caller's single SaveChanges commits it atomically.
    private int GenerateInto(AppDbContext db, IReadOnlyList<RecurringTransaction> profiles, DateOnly asOf)
    {
        var now = clock.GetUtcNow();
        var created = 0;

        foreach (var profile in profiles)
        {
            var guard = 0;
            while (profile.NextDueDate <= asOf && guard++ < MaxCatchUpPerProfile)
            {
                var occurrence = profile.NextDueDate;
                db.Transactions.Add(new Transaction
                {
                    UserId = profile.UserId,
                    CreatedByUserId = profile.CreatedByUserId,
                    CategoryId = profile.CategoryId,
                    AmountMinor = profile.AmountMinor,
                    Currency = profile.Currency,
                    Date = occurrence,
                    Description = profile.Description,
                    Merchant = profile.Merchant,
                    CreatedAt = now,
                });

                profile.LastGeneratedDate = occurrence;
                profile.NextDueDate = RecurringTransaction.NextAfter(occurrence, profile.Frequency, profile.StartDate);
                created++;
            }
        }

        return created;
    }

    private static void ValidateFrequency(RecurrenceFrequency frequency)
    {
        if (!Enum.IsDefined(frequency))
            throw new RecurringTransactionException("Pick how often it repeats.");
    }

    // A missing date binds to 0001-01-01 and a typo year would flood the ledger with backfill.
    private void ValidateStartDate(DateOnly startDate)
    {
        if (startDate == default || startDate < Today.AddYears(-1))
            throw new RecurringTransactionException("Pick a start date within the last year.");
    }

    private static long ValidateAmount(decimal amount)
    {
        if (amount <= 0)
            throw new RecurringTransactionException("Amount must be positive.");
        if (!Money.TryToMinor(amount, out var minor, out var error))
            throw new RecurringTransactionException(error);
        return minor;
    }

    private static async Task EnsureOwnCategoryAsync(
        AppDbContext db, string userId, int categoryId, bool checkArchived, CancellationToken ct)
    {
        var ok = await db.Categories.AnyAsync(c => c.Id == categoryId && c.UserId == userId
            && (!checkArchived || !c.IsArchived), ct);
        if (!ok)
            throw new RecurringTransactionException("Pick one of your own categories.");
    }
}
