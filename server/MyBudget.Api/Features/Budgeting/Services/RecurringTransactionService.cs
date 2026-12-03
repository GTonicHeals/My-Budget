using Microsoft.EntityFrameworkCore;
using MyBudget.Common;
using MyBudget.Data;
using MyBudget.Features.Budgeting.Domain;
using MyBudget.Features.Budgeting.Dtos;
using MyBudget.Features.Debts.Domain;
using MyBudget.Features.Savings.Domain;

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

    // Each ledger's dates follow its owner's time zone.
    private Task<DateOnly> TodayAsync(AppDbContext db, string userId, CancellationToken ct) =>
        UserCalendar.TodayAsync(db, clock, userId, ct);

    public async Task<List<RecurringTransaction>> GetAllAsync(string userId, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.RecurringTransactions
            .Where(r => r.UserId == userId)
            .Include(r => r.Category)
            .Include(r => r.SavingsAccount)
            .Include(r => r.Debt)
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
        var today = await TodayAsync(db, userId, ct);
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

    /// <summary>
    /// What the caller can allocate recurring income to: their own active goals, and their own active debts that
    /// still owe something. Sharing is not modelled, so only the caller's own items appear.
    /// </summary>
    public async Task<(List<AllocationGoalOption> Goals, List<AllocationDebtOption> Debts)> GetAllocationOptionsAsync(
        string userId, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var goals = await db.SavingsAccounts
            .Where(g => g.UserId == userId && !g.IsArchived)
            .OrderBy(g => g.Name)
            .Select(g => new AllocationGoalOption(g.Id, g.Name))
            .ToListAsync(ct);
        var debts = await db.Debts
            .Where(d => d.UserId == userId && !d.IsArchived && d.CurrentBalanceMinor > 0)
            .OrderBy(d => d.Name)
            .Select(d => new AllocationDebtOption(d.Id, d.Name, d.CurrentBalanceMinor))
            .ToListAsync(ct);
        return (goals, debts);
    }

    /// <summary>
    /// Adds a profile to the ledger of <paramref name="userId"/>. <paramref name="actorUserId"/> (default: the
    /// ledger user) is who created it, a joint partner when they add to the shared ledger; goal and debt
    /// allocations are checked against, and generated for, that actor. Throws
    /// <see cref="RecurringTransactionException"/> on a bad amount or a category that isn't the ledger's active one.
    /// </summary>
    public async Task<RecurringTransaction> AddAsync(
        string userId, RecurringTransactionInput input, string? actorUserId = null, CancellationToken ct = default)
    {
        actorUserId ??= userId;
        var minor = ValidateAmount(input.Amount);
        ValidateFrequency(input.Frequency);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        ValidateStartDate(input.StartDate, await TodayAsync(db, userId, ct));
        await EnsureOwnCategoryAsync(db, userId, input.CategoryId, checkArchived: true, ct);
        await EnsureAllocationTargetsAsync(db, userId, actorUserId, input, checkSavings: true, checkDebt: true, ct);

        var entity = new RecurringTransaction
        {
            UserId = userId,
            CreatedByUserId = actorUserId,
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
        ApplyAllocation(entity, input);
        ApplyDebtAllocation(entity, input);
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
            ValidateStartDate(input.StartDate, await TodayAsync(db, userId, ct));
        await EnsureOwnCategoryAsync(db, userId, input.CategoryId, checkArchived: input.CategoryId != entity.CategoryId, ct);
        // A goal or debt is checked only when the target changes, so an unrelated edit is never blocked by a
        // target that was archived since.
        // A goal or debt belongs to the payer (the creator, who is credited on generation), not the editor.
        await EnsureAllocationTargetsAsync(db, userId, entity.CreatedByUserId ?? entity.UserId, input,
            checkSavings: input.SavingsAccountId != entity.SavingsAccountId,
            checkDebt: input.DebtId != entity.DebtId, ct);

        entity.CategoryId = input.CategoryId;
        entity.AmountMinor = minor;
        entity.Currency = input.Currency;
        entity.Description = input.Description;
        entity.Merchant = input.Merchant;
        entity.Frequency = input.Frequency;
        entity.StartDate = input.StartDate;
        ApplyAllocation(entity, input);
        ApplyDebtAllocation(entity, input);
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
            var today = await TodayAsync(db, userId, ct);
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
        GenerateAsync(userId, ct);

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

    /// <summary>Generates any transactions due across all users, each as of their own today. Used by the background
    /// pass. Returns the number created.</summary>
    public async Task<int> GenerateAllDueAsync(CancellationToken ct = default)
    {
        string[] userIds;
        await using (var db = await dbFactory.CreateDbContextAsync(ct))
        {
            // Anyone it is already this date for, anywhere; each user's own pass then applies their zone.
            var asOf = UserCalendar.LatestToday(clock.GetUtcNow());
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
    private async Task<int> GenerateAsync(string userId, CancellationToken ct)
    {
        for (var attempt = 0; ; attempt++)
        {
            await using var db = await dbFactory.CreateDbContextAsync(ct);
            var asOf = await TodayAsync(db, userId, ct);
            var due = await db.RecurringTransactions
                .Include(r => r.Category)
                .Include(r => r.SavingsAccount)
                .Include(r => r.Debt)
                .Where(r => r.UserId == userId)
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

    // For each profile, emits one occurrence per missed step up to asOf, advancing the schedule each step
    // (catch-up). With a savings goal or debt allocation the occurrence is split: the spendable remainder is the
    // ledger transaction, and the diverted portions credit the goal (balance + Paycheck contribution) or pay the
    // debt (balance + Paycheck payment). Mutates tracked entities; the caller's single SaveChanges commits the
    // transaction, the balances, the ledger rows and the schedule advance together. The goal's and debt's
    // balances are concurrency tokens, so a stale read throws and the whole save writes nothing; the caller's
    // retry then re-reads, so an allocation is never double-posted or posted without its transaction.
    // An archived goal or debt receives nothing: that part of the occurrence stays in the posted income.
    private int GenerateInto(AppDbContext db, IReadOnlyList<RecurringTransaction> profiles, DateOnly asOf)
    {
        var now = clock.GetUtcNow();
        var created = 0;

        foreach (var profile in profiles)
        {
            // Only income is split; allocation fields on any other row are ignored (backstop to validation).
            var splits = profile.Category.Kind == CategoryKind.Income;
            var goal = splits && profile.SavingsAccount is { IsArchived: false } g ? g : null;
            var debt = splits && profile.Debt is { IsArchived: false } d ? d : null;
            var guard = 0;
            while (profile.NextDueDate <= asOf && guard++ < MaxCatchUpPerProfile)
            {
                var occurrence = profile.NextDueDate;
                var allocation = goal is null ? 0 : profile.ComputeAllocationMinor(profile.AmountMinor);
                var spendableMinor = profile.AmountMinor - allocation;

                // A flat debt payoff from what remains, capped at the debt's outstanding balance (which falls
                // within a catch-up run) so a generated paycheck never overpays.
                var debtPayment = ComputeDebtPaymentMinor(profile, debt, spendableMinor);
                spendableMinor -= debtPayment;

                // Skip a zero-value row when the occurrence is fully allocated.
                if (spendableMinor > 0)
                {
                    db.Transactions.Add(new Transaction
                    {
                        UserId = profile.UserId,
                        CreatedByUserId = profile.CreatedByUserId,
                        CategoryId = profile.CategoryId,
                        AmountMinor = spendableMinor,
                        Currency = profile.Currency,
                        Date = occurrence,
                        Description = profile.Description,
                        Merchant = profile.Merchant,
                        CreatedAt = now,
                    });
                }

                if (allocation > 0 && goal is not null)
                {
                    db.SavingsContributions.Add(new SavingsContribution
                    {
                        UserId = profile.CreatedByUserId ?? profile.UserId,
                        SavingsAccountId = goal.Id,
                        AmountMinor = allocation,
                        Date = occurrence,
                        Source = SavingsContributionSource.Paycheck,
                        Note = $"Auto allocation from {profile.Description ?? "recurring income"}",
                        CreatedAt = now,
                    });
                    goal.CurrentBalanceMinor += allocation;
                }

                if (debtPayment > 0 && debt is not null)
                {
                    db.DebtPayments.Add(new DebtPayment
                    {
                        UserId = profile.CreatedByUserId ?? profile.UserId,
                        DebtId = debt.Id,
                        AmountMinor = debtPayment,
                        Date = occurrence,
                        Source = DebtPaymentSource.Paycheck,
                        Note = $"Auto payoff from {profile.Description ?? "recurring income"}",
                        CreatedAt = now,
                    });
                    debt.CurrentBalanceMinor -= debtPayment;
                }

                profile.LastGeneratedDate = occurrence;
                profile.NextDueDate = RecurringTransaction.NextAfter(occurrence, profile.Frequency, profile.StartDate);
                created++;
            }
        }

        return created;
    }

    /// <summary>
    /// How much of an occurrence goes to debt payoff: the configured flat amount, clamped to what is left
    /// spendable and to the debt's remaining balance. 0 when there is no (active) debt or it is cleared.
    /// </summary>
    private static long ComputeDebtPaymentMinor(RecurringTransaction profile, Debt? debt, long spendableMinor)
    {
        if (debt is null || spendableMinor <= 0)
            return 0;
        if (profile.DebtAllocationAmountMinor is not { } flat || flat <= 0)
            return 0;
        return Math.Clamp(flat, 0, Math.Min(spendableMinor, debt.CurrentBalanceMinor));
    }

    // The category must be the ledger user's; a goal or debt must be the payer's own and active. Reuses slice 2's
    // wording for the rejection.
    private static async Task EnsureAllocationTargetsAsync(
        AppDbContext db, string userId, string payerUserId, RecurringTransactionInput input,
        bool checkSavings, bool checkDebt, CancellationToken ct)
    {
        var hasSavings = input.SavingsAccountId is not null;
        if (hasSavings || DebtAllocationApplies(input))
        {
            var kind = await db.Categories.Where(c => c.Id == input.CategoryId && c.UserId == userId)
                .Select(c => (CategoryKind?)c.Kind).FirstOrDefaultAsync(ct);
            if (kind != CategoryKind.Income)
                throw new RecurringTransactionException("Only income can be split to a savings goal or debt.");
        }
        if (input.SavingsAllocationAmount is < 0 || input.DebtAllocationAmount is < 0)
            throw new RecurringTransactionException("Allocation amount can't be negative.");
        if (hasSavings && input.SavingsAllocationAmount is null && input.SavingsAllocationPercentage is < 0 or > 100)
            throw new RecurringTransactionException("Allocation percentage must be between 0 and 100.");
        if (checkSavings && input.SavingsAccountId is { } goalId
            && !await db.SavingsAccounts.AnyAsync(g => g.Id == goalId && g.UserId == payerUserId && !g.IsArchived, ct))
            throw new RecurringTransactionException("That savings goal isn't available.");
        if (checkDebt && input.DebtId is { } debtId && DebtAllocationApplies(input)
            && !await db.Debts.AnyAsync(d => d.Id == debtId && d.UserId == payerUserId && !d.IsArchived, ct))
            throw new RecurringTransactionException("That debt isn't available.");
    }

    private static bool DebtAllocationApplies(RecurringTransactionInput input) =>
        input.DebtId is not null && input.DebtAllocationAmount is > 0;

    // Normalises the savings fields: nothing without a goal, and a flat amount takes precedence over a
    // percentage (never both).
    private static void ApplyAllocation(RecurringTransaction entity, RecurringTransactionInput input)
    {
        if (input.SavingsAccountId is null)
        {
            entity.SavingsAccountId = null;
            entity.SavingsAllocationAmountMinor = null;
            entity.SavingsAllocationPercentage = null;
            return;
        }

        entity.SavingsAccountId = input.SavingsAccountId;
        if (input.SavingsAllocationAmount is { } flat)
        {
            entity.SavingsAllocationAmountMinor = ValidateAmountOrZero(flat);
            entity.SavingsAllocationPercentage = null;
        }
        else
        {
            entity.SavingsAllocationAmountMinor = null;
            entity.SavingsAllocationPercentage = input.SavingsAllocationPercentage;
        }
    }

    // A target debt plus a positive flat amount, or nothing. Independent of any savings allocation.
    private static void ApplyDebtAllocation(RecurringTransaction entity, RecurringTransactionInput input)
    {
        if (!DebtAllocationApplies(input))
        {
            entity.DebtId = null;
            entity.DebtAllocationAmountMinor = null;
            return;
        }

        entity.DebtId = input.DebtId;
        entity.DebtAllocationAmountMinor = ValidateAmountOrZero(input.DebtAllocationAmount!.Value);
    }

    private static long ValidateAmountOrZero(decimal amount)
    {
        if (!Money.TryToMinor(amount, out var minor, out var error))
            throw new RecurringTransactionException(error);
        return minor;
    }

    private static void ValidateFrequency(RecurrenceFrequency frequency)
    {
        if (!Enum.IsDefined(frequency))
            throw new RecurringTransactionException("Pick how often it repeats.");
    }

    // A missing date binds to 0001-01-01 and a typo year would flood the ledger with backfill.
    private static void ValidateStartDate(DateOnly startDate, DateOnly today)
    {
        if (startDate == default || startDate < today.AddYears(-1))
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
