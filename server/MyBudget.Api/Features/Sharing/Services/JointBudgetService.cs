using Microsoft.EntityFrameworkCore;
using MyBudget.Common;
using MyBudget.Data;
using MyBudget.Features.Budgeting.Domain;
using MyBudget.Features.Budgeting.Services;
using MyBudget.Features.Savings.Domain;
using MyBudget.Features.Sharing.Domain;

namespace MyBudget.Features.Sharing.Services;

/// <summary>Outcome of a joint lifecycle action; the API maps each non-Ok value to a ProblemDetails status.</summary>
public enum JointActionStatus { Ok, NotAPartner, CannotPartnerSelf, AlreadyLinked, NotFound }

/// <summary>The caller's joint row (either side). <see cref="PartnerName"/> is the other user's display name, never an email.
/// The two personal counts are only non-zero for the Active partner (what "Bring my N …" offers).</summary>
public sealed record JointState(int Id, JointBudgetStatus Status, bool LedgerIsMine, string PartnerUserId, string PartnerName,
    bool ProposedByMe, int PersonalRecurringCount, int PersonalTransactionCountThisMonth = 0);

/// <summary>A confirmed family partner the caller could propose a joint budget to.</summary>
public sealed record JointCandidate(string UserId, string Name);

/// <summary>
/// Joint household lifecycle: propose / accept / decline / cancel / leave, and bringing the
/// partner's recurring items and recent transactions into the ledger. Every method is scoped by the caller id.
/// In-app notifications only; this never sends email.
/// </summary>
public interface IJointBudgetService
{
    Task<JointActionStatus> ProposeAsync(string proposerUserId, string partnerUserId, bool useMyBudget, CancellationToken ct = default);
    Task<JointActionStatus> AcceptAsync(string userId, CancellationToken ct = default);
    Task<JointActionStatus> DeclineAsync(string userId, CancellationToken ct = default);
    Task<JointActionStatus> CancelAsync(string userId, CancellationToken ct = default);
    Task<JointActionStatus> LeaveAsync(string userId, CancellationToken ct = default);

    /// <summary>Moves the partner's active personal recurring items into the ledger; null unless the caller is the Active partner.</summary>
    Task<int?> ImportRecurringAsync(string userId, CancellationToken ct = default);

    /// <summary>Moves the partner's Standard, checking-funded rows dated on/after <paramref name="since"/> into the ledger;
    /// null unless the caller is the Active partner.</summary>
    Task<int?> ImportTransactionsAsync(string userId, DateOnly since, CancellationToken ct = default);

    Task<JointState?> GetStateAsync(string userId, CancellationToken ct = default);

    /// <summary>Confirmed partners in either direction; empty while the caller is in any joint row.</summary>
    Task<IReadOnlyList<JointCandidate>> GetCandidatesAsync(string userId, CancellationToken ct = default);

    /// <summary>Before an account is deleted: ends any joint row the user is on (either side), sending imported rows back
    /// to the partner first, so the user's cascade delete never takes the partner's data with it. An Active joint also leaves
    /// the survivor a JointLeft notification.</summary>
    Task EndForAccountDeletionAsync(string userId, CancellationToken ct = default);
}

public sealed class JointBudgetService(
    IDbContextFactory<AppDbContext> dbFactory,
    TimeProvider clock,
    ILogger<JointBudgetService> logger) : IJointBudgetService
{
    private const string FallbackName = "Partner";


    public async Task<JointActionStatus> ProposeAsync(string proposerUserId, string partnerUserId, bool useMyBudget,
        CancellationToken ct = default)
    {
        if (proposerUserId == partnerUserId)
            return JointActionStatus.CannotPartnerSelf;

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        if (!await PartnershipPolicy.IsConfirmedPartnerAsync(db, proposerUserId, partnerUserId, ct)
            && !await PartnershipPolicy.IsConfirmedPartnerAsync(db, partnerUserId, proposerUserId, ct))
            return JointActionStatus.NotAPartner;

        if (await db.JointBudgets.AnyAsync(j =>
                j.LedgerUserId == proposerUserId || j.PartnerUserId == proposerUserId
                || j.LedgerUserId == partnerUserId || j.PartnerUserId == partnerUserId, ct))
            return JointActionStatus.AlreadyLinked;

        var now = clock.GetUtcNow();
        var joint = new JointBudget
        {
            LedgerUserId = useMyBudget ? proposerUserId : partnerUserId,
            PartnerUserId = useMyBudget ? partnerUserId : proposerUserId,
            ProposedByUserId = proposerUserId,
            Status = JointBudgetStatus.Proposed,
            CreatedAt = now,
        };
        db.JointBudgets.Add(joint);
        BudgetNotificationRows.AddJointEvent(db, partnerUserId, proposerUserId, joint.LedgerUserId,
            BudgetNotificationKind.JointProposed, now);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // A concurrent proposal won the unique (ledger / partner) index.
            return JointActionStatus.AlreadyLinked;
        }

        Log(joint.Id, "proposed");
        return JointActionStatus.Ok;
    }

    public async Task<JointActionStatus> AcceptAsync(string userId, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var joint = await FindIncomingProposalAsync(db, userId, ct);
        if (joint is null)
            return JointActionStatus.NotFound;

        var now = clock.GetUtcNow();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        // The unique (ledger) / (partner) indexes don't stop one user being ledger here and partner on another row.
        if (await db.JointBudgets.AnyAsync(j => j.Id != joint.Id
                && (j.LedgerUserId == joint.LedgerUserId || j.PartnerUserId == joint.LedgerUserId
                    || j.LedgerUserId == joint.PartnerUserId || j.PartnerUserId == joint.PartnerUserId), ct))
            return JointActionStatus.AlreadyLinked;
        joint.Status = JointBudgetStatus.Active;
        joint.AcceptedAt = now;

        // Every existing viewer/editor check (and the resolver) keys off this share.
        var share = await db.BudgetShares.FirstOrDefaultAsync(
            s => s.OwnerUserId == joint.LedgerUserId && s.MemberUserId == joint.PartnerUserId, ct);
        if (share is null)
            db.BudgetShares.Add(new BudgetShare
            {
                OwnerUserId = joint.LedgerUserId, MemberUserId = joint.PartnerUserId, Role = BudgetRole.Editor, GrantedAt = now,
            });
        else if (share.Role == BudgetRole.Viewer)
            share.Role = BudgetRole.Editor;

        BudgetNotificationRows.AddJointEvent(db, joint.ProposedByUserId, userId, joint.LedgerUserId,
            BudgetNotificationKind.JointAccepted, now);
        if (!await TrySaveAsync(db, ct))
            return JointActionStatus.NotFound;
        await tx.CommitAsync(ct);

        Log(joint.Id, "accepted");
        return JointActionStatus.Ok;
    }

    public async Task<JointActionStatus> DeclineAsync(string userId, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var joint = await FindIncomingProposalAsync(db, userId, ct);
        if (joint is null)
            return JointActionStatus.NotFound;

        db.JointBudgets.Remove(joint);
        BudgetNotificationRows.AddJointEvent(db, joint.ProposedByUserId, userId, joint.LedgerUserId,
            BudgetNotificationKind.JointDeclined, clock.GetUtcNow());
        if (!await TrySaveAsync(db, ct))
            return JointActionStatus.NotFound;

        Log(joint.Id, "declined");
        return JointActionStatus.Ok;
    }

    public async Task<JointActionStatus> CancelAsync(string userId, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var joint = await db.JointBudgets.FirstOrDefaultAsync(
            j => j.Status == JointBudgetStatus.Proposed && j.ProposedByUserId == userId, ct);
        if (joint is null)
            return JointActionStatus.NotFound;

        // No notification for a cancel: the recipient's unread proposal simply disappears.
        var recipient = Other(joint, userId);
        var unread = await db.BudgetNotifications
            .Where(n => n.RecipientUserId == recipient && n.LedgerUserId == joint.LedgerUserId
                && n.Kind == BudgetNotificationKind.JointProposed && n.ReadAt == null)
            .ToListAsync(ct);
        db.BudgetNotifications.RemoveRange(unread);
        db.JointBudgets.Remove(joint);
        if (!await TrySaveAsync(db, ct))
            return JointActionStatus.NotFound;

        Log(joint.Id, "cancelled");
        return JointActionStatus.Ok;
    }

    public async Task<JointActionStatus> LeaveAsync(string userId, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var joint = await db.JointBudgets.FirstOrDefaultAsync(j => j.Status == JointBudgetStatus.Active
            && (j.LedgerUserId == userId || j.PartnerUserId == userId), ct);
        if (joint is null)
            return JointActionStatus.NotFound;

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        // Tagged (imported) rows go back before the row is deleted; the BudgetShare stays.
        await JointUnwind.SendBackAsync(db, joint, ct);
        db.JointBudgets.Remove(joint);
        BudgetNotificationRows.AddJointEvent(db, Other(joint, userId), userId, joint.LedgerUserId,
            BudgetNotificationKind.JointLeft, clock.GetUtcNow());
        // A concurrent leave (the other partner, or a double-click) already deleted the row: report NotFound, not 500.
        if (!await TrySaveAsync(db, ct))
            return JointActionStatus.NotFound;
        await tx.CommitAsync(ct);

        Log(joint.Id, "left");
        return JointActionStatus.Ok;
    }

    public async Task<int?> ImportRecurringAsync(string userId, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var joint = await FindActiveAsPartnerAsync(db, userId, ct);
        if (joint is null)
            return null;

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        // Inactive items stay personal.
        var items = await db.RecurringTransactions
            .Where(r => r.UserId == userId && r.IsActive)
            .ToListAsync(ct);
        var map = new CategoryMap(db, joint.LedgerUserId);
        foreach (var r in items)
        {
            var original = r.CategoryId;
            r.CategoryId = await map.MapAsync(original, ct);
            r.UserId = joint.LedgerUserId;
            r.CreatedByUserId = userId;
            r.ImportedViaJointBudgetId = joint.Id;
            r.ImportedFromCategoryId = original;
        }
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        Log(joint.Id, "imported recurring");
        return items.Count;
    }

    public async Task<int?> ImportTransactionsAsync(string userId, DateOnly since, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var joint = await FindActiveAsPartnerAsync(db, userId, ct);
        if (joint is null)
            return null;

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        // Transfer rows stay personal: their savings/debt legs belong to the personal checking pool.
        var rows = await MovableTransactions(db, userId).Where(t => t.Date >= since).ToListAsync(ct);
        var map = new CategoryMap(db, joint.LedgerUserId);
        foreach (var t in rows)
        {
            var original = t.CategoryId;
            t.CategoryId = await map.MapAsync(original, ct);
            t.UserId = joint.LedgerUserId;
            t.CreatedByUserId = userId;
            t.ImportedViaJointBudgetId = joint.Id;
            t.ImportedFromCategoryId = original;
        }
        // The partner's checking-funded savings allocations in the same window move with the income they came from,
        // or the joint pool would hold the whole paycheck while the personal pool kept the allocation's draw-down.
        // Spend legs stay with the personal pool.
        var legs = await db.SavingsContributions
            .Where(c => c.UserId == userId && c.LedgerUserId == null && c.ImportedViaJointBudgetId == null
                        && c.Source == SavingsContributionSource.IncomeAllocation && c.Date >= since)
            .ToListAsync(ct);
        foreach (var c in legs)
        {
            c.LedgerUserId = joint.LedgerUserId;
            c.ImportedViaJointBudgetId = joint.Id;
        }
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        Log(joint.Id, "imported transactions");
        return rows.Count;
    }

    public async Task<JointState?> GetStateAsync(string userId, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var joint = await JointLedger.FindAsync(db, userId, ct);
        if (joint is null)
            return null;

        var other = Other(joint, userId);
        var name = await db.Users.Where(u => u.Id == other).Select(u => u.DisplayName).FirstOrDefaultAsync(ct);
        var activePartner = joint.Status == JointBudgetStatus.Active && joint.PartnerUserId == userId;
        var recurring = 0;
        var transactions = 0;
        if (activePartner)
        {
            recurring = await db.RecurringTransactions.CountAsync(r => r.UserId == userId && r.IsActive, ct);
            var today = await UserCalendar.TodayAsync(db, clock, userId, ct);
            var first = new DateOnly(today.Year, today.Month, 1);
            transactions = await MovableTransactions(db, userId).CountAsync(t => t.Date >= first, ct);
        }

        return new JointState(joint.Id, joint.Status, joint.LedgerUserId == userId, other,
            string.IsNullOrWhiteSpace(name) ? FallbackName : name, joint.ProposedByUserId == userId,
            recurring, transactions);
    }

    public async Task<IReadOnlyList<JointCandidate>> GetCandidatesAsync(string userId, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        if (await JointLedger.FindAsync(db, userId, ct) is not null)
            return [];

        // Confirmed partners in either direction (PartnershipPolicy's three relationships, both ways).
        var ids = new HashSet<string>();
        ids.UnionWith(await db.BudgetShares.Where(s => s.OwnerUserId == userId).Select(s => s.MemberUserId).ToListAsync(ct));
        ids.UnionWith(await db.BudgetShares.Where(s => s.MemberUserId == userId).Select(s => s.OwnerUserId).ToListAsync(ct));
        ids.UnionWith(await db.SavingsAccountMembers
            .Where(m => db.SavingsAccounts.Any(a => a.Id == m.SavingsAccountId && a.UserId == userId))
            .Select(m => m.UserId).ToListAsync(ct));
        ids.UnionWith(await db.SavingsAccountMembers.Where(m => m.UserId == userId)
            .Join(db.SavingsAccounts, m => m.SavingsAccountId, a => a.Id, (m, a) => a.UserId).ToListAsync(ct));
        ids.UnionWith(await db.DebtMembers
            .Where(m => db.Debts.Any(d => d.Id == m.DebtId && d.UserId == userId))
            .Select(m => m.UserId).ToListAsync(ct));
        ids.UnionWith(await db.DebtMembers.Where(m => m.UserId == userId)
            .Join(db.Debts, m => m.DebtId, d => d.Id, (m, d) => d.UserId).ToListAsync(ct));
        ids.Remove(userId);
        if (ids.Count > 0)
        {
            var linked = await db.JointBudgets
                .Where(j => ids.Contains(j.LedgerUserId) || ids.Contains(j.PartnerUserId))
                .Select(j => new { j.LedgerUserId, j.PartnerUserId })
                .ToListAsync(ct);
            ids.ExceptWith(linked.SelectMany(j => new[] { j.LedgerUserId, j.PartnerUserId }));
        }
        if (ids.Count == 0)
            return [];

        var users = await db.Users.Where(u => ids.Contains(u.Id)).Select(u => new { u.Id, u.DisplayName }).ToListAsync(ct);
        return users
            .Select(u => new JointCandidate(u.Id, string.IsNullOrWhiteSpace(u.DisplayName) ? FallbackName : u.DisplayName))
            .OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(c => c.UserId, StringComparer.Ordinal)
            .ToList();
    }

    public async Task EndForAccountDeletionAsync(string userId, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var jointId = await EndForAccountDeletionAsync(db, userId, clock.GetUtcNow(), ct);
        await tx.CommitAsync(ct);

        if (jointId is { } id)
            Log(id, "ended by account deletion");
    }

    /// <summary>
    /// <see cref="EndForAccountDeletionAsync(string, CancellationToken)"/> on the caller's context: call inside the caller's
    /// DB transaction. Saves. Returns the ended joint row's id, or null when the user was in none.
    /// </summary>
    internal static async Task<int?> EndForAccountDeletionAsync(AppDbContext db, string userId, DateTimeOffset now,
        CancellationToken ct)
    {
        var joint = await db.JointBudgets.FirstOrDefaultAsync(j => j.LedgerUserId == userId || j.PartnerUserId == userId, ct);
        if (joint is null)
            return null;

        // Without this, deleting the LEDGER user would cascade the partner's imported rows away.
        await JointUnwind.SendBackAsync(db, joint, ct);
        db.JointBudgets.Remove(joint);
        if (joint.Status == JointBudgetStatus.Active)
        {
            // The survivor is told; the notification is keyed to their own ledger so the deleted user's cascade
            // (BudgetNotification.LedgerUserId) can't take it, and the actor id is nulled by the delete ("Your partner").
            var survivor = Other(joint, userId);
            BudgetNotificationRows.AddJointEvent(db, survivor, userId, survivor, BudgetNotificationKind.JointLeft, now);
        }
        await db.SaveChangesAsync(ct);
        return joint.Id;
    }

    /// <summary>Saves; false when the joint row changed underneath us (e.g. a concurrent cancel/decline deleted it), which
    /// the caller reports as NotFound. A still-open DB transaction rolls back on dispose.</summary>
    private static async Task<bool> TrySaveAsync(AppDbContext db, CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
            return true;
        }
        catch (DbUpdateConcurrencyException)
        {
            return false;
        }
    }

    /// <summary>The partner's rows a backfill may move (and that the "Bring my N transactions" count reports). Reconciliation
    /// true-ups stay personal: they correct the partner's own checking against their bank.</summary>
    private static IQueryable<Transaction> MovableTransactions(AppDbContext db, string userId) =>
        db.Transactions.Where(t => t.UserId == userId && t.Type == TransactionType.Standard
            && t.Description != TransactionService.ReconciliationDescription
            && t.Category.Name != TransactionService.ReconciliationCreditCategoryName
            && t.Category.Name != TransactionService.ReconciliationDebitCategoryName);

    /// <summary>A Proposed row the caller can answer: they are on it and are not the proposer.</summary>
    private static Task<JointBudget?> FindIncomingProposalAsync(AppDbContext db, string userId, CancellationToken ct) =>
        db.JointBudgets.FirstOrDefaultAsync(j => j.Status == JointBudgetStatus.Proposed && j.ProposedByUserId != userId
            && (j.LedgerUserId == userId || j.PartnerUserId == userId), ct);

    private static Task<JointBudget?> FindActiveAsPartnerAsync(AppDbContext db, string userId, CancellationToken ct) =>
        db.JointBudgets.AsNoTracking()
            .FirstOrDefaultAsync(j => j.Status == JointBudgetStatus.Active && j.PartnerUserId == userId, ct);

    private static string Other(JointBudget joint, string userId) =>
        joint.LedgerUserId == userId ? joint.PartnerUserId : joint.LedgerUserId;

    private void Log(int jointBudgetId, string action) =>
        logger.LogInformation("Joint budget {JointBudgetId} {Action}", jointBudgetId, action);
}

/// <summary>
/// Maps categories across ledgers for one batch (import into the ledger, or send-back to the partner), caching by source
/// category id so each source maps once. New and restored categories are saved immediately (inside the caller's DB
/// transaction) so later lookups in the batch see them.
/// </summary>
internal sealed class CategoryMap(AppDbContext db, string toLedgerUserId)
{
    private readonly Dictionary<int, int> _cache = [];

    public async Task<int> MapAsync(int fromCategoryId, CancellationToken ct)
    {
        if (_cache.TryGetValue(fromCategoryId, out var mapped))
            return mapped;
        var from = await db.Categories.AsNoTracking().FirstAsync(c => c.Id == fromCategoryId, ct);
        mapped = from.UserId == toLedgerUserId ? from.Id : await JointUnwind.MapCategoryAsync(db, from, toLedgerUserId, ct);
        _cache[fromCategoryId] = mapped;
        return mapped;
    }
}

/// <summary>Shared by <see cref="JointBudgetService"/> (leave, imports) and <see cref="SharingService"/> (budget-revoke).</summary>
internal static class JointUnwind
{
    private const int MaxNameLength = 50;   // CategoryService naming rule

    /// <summary>
    /// Sends every row and recurring item imported via <paramref name="joint"/> back to the partner's personal ledger and
    /// original category (or, when that category is gone, the joint category mapped by name into the partner ledger),
    /// clearing the actor stamp and both tags; also every recurring item the partner created in the ledger (mapped by
    /// name), and the imported savings allocation legs (back onto the partner's own checking pool). Untagged rows stay in
    /// the ledger. Call inside the caller's DB transaction,
    /// before the joint row is deleted; the caller saves.
    /// </summary>
    public static async Task SendBackAsync(AppDbContext db, JointBudget joint, CancellationToken ct)
    {
        var partner = joint.PartnerUserId;
        var map = new CategoryMap(db, partner);
        // Originals that still exist and still belong to the partner.
        var originals = (await db.Transactions.Where(t => t.ImportedViaJointBudgetId == joint.Id && t.ImportedFromCategoryId != null)
                .Select(t => t.ImportedFromCategoryId!.Value)
                .Concat(db.RecurringTransactions.Where(r => r.ImportedViaJointBudgetId == joint.Id && r.ImportedFromCategoryId != null)
                    .Select(r => r.ImportedFromCategoryId!.Value))
                .ToListAsync(ct)).Distinct().ToList();
        var valid = (await db.Categories.Where(c => originals.Contains(c.Id) && c.UserId == partner).Select(c => c.Id).ToListAsync(ct))
            .ToHashSet();

        async Task<int> TargetAsync(int? original, int current) =>
            original is { } id && valid.Contains(id) ? id : await map.MapAsync(current, ct);

        foreach (var t in await db.Transactions.Where(t => t.ImportedViaJointBudgetId == joint.Id).ToListAsync(ct))
        {
            t.CategoryId = await TargetAsync(t.ImportedFromCategoryId, t.CategoryId);
            t.UserId = partner;
            t.CreatedByUserId = null;
            t.ImportedViaJointBudgetId = null;
            t.ImportedFromCategoryId = null;
        }
        // Imported items, plus any item the partner created in the ledger while joint (it pays into the partner's
        // pots/debts, so it must not keep running there). Transactions logged while joint stay.
        foreach (var r in await db.RecurringTransactions
                     .Where(r => r.ImportedViaJointBudgetId == joint.Id
                                 || (r.UserId == joint.LedgerUserId && r.CreatedByUserId == partner))
                     .ToListAsync(ct))
        {
            var original = r.ImportedViaJointBudgetId == joint.Id ? r.ImportedFromCategoryId : null;
            r.CategoryId = await TargetAsync(original, r.CategoryId);
            r.UserId = partner;
            r.CreatedByUserId = null;
            r.ImportedViaJointBudgetId = null;
            r.ImportedFromCategoryId = null;
        }
        // Allocation legs the import moved onto the joint checking pool go back to the partner's personal pool.
        foreach (var c in await db.SavingsContributions.Where(c => c.ImportedViaJointBudgetId == joint.Id).ToListAsync(ct))
        {
            c.LedgerUserId = null;
            c.ImportedViaJointBudgetId = null;
        }
    }

    /// <summary>
    /// The category in <paramref name="toLedgerUserId"/>'s ledger that <paramref name="fromCategory"/> maps to, by name
    /// (case-insensitive) and kind: an active match; else an archived match, which is restored; else, when the name is taken
    /// by the other kind, <c>"{Name} ({Kind})"</c> (name part truncated so it fits 50 characters); else a new copy (color,
    /// icon, group, weekly view). An archived source never restores a match and its copy is created archived. Returns its id; saves when it creates or restores.
    /// </summary>
    public static async Task<int> MapCategoryAsync(AppDbContext db, Category fromCategory, string toLedgerUserId,
        CancellationToken ct)
    {
        var name = fromCategory.Name;
        for (var attempt = 0; ; attempt++)
        {
            var lower = name.ToLower();
            var sameName = await db.Categories
                .Where(c => c.UserId == toLedgerUserId && c.Name.ToLower() == lower)
                .ToListAsync(ct);
            var match = sameName.Where(c => c.Kind == fromCategory.Kind).OrderBy(c => c.IsArchived).FirstOrDefault();
            if (match is not null)
            {
                // An archived source never un-archives the target (it would clutter the ledger's pickers).
                if (match.IsArchived && !fromCategory.IsArchived)
                {
                    match.IsArchived = false;
                    await db.SaveChangesAsync(ct);
                }
                return match.Id;
            }

            if (sameName.Count == 0)
            {
                var copy = new Category
                {
                    UserId = toLedgerUserId,
                    Name = name,
                    Kind = fromCategory.Kind,
                    ColorHex = fromCategory.ColorHex,
                    Icon = fromCategory.Icon,
                    Group = fromCategory.Group,
                    ShowWeekly = fromCategory.ShowWeekly && fromCategory.Kind == CategoryKind.Expense,
                    IsArchived = fromCategory.IsArchived,
                };
                db.Categories.Add(copy);
                await db.SaveChangesAsync(ct);
                return copy.Id;
            }

            // Taken by the other kind: suffix with the kind (and a counter if even that is taken by the other kind).
            var suffix = attempt == 0 ? $" ({fromCategory.Kind})" : $" ({fromCategory.Kind} {attempt + 1})";
            var stem = fromCategory.Name.Length + suffix.Length > MaxNameLength
                ? fromCategory.Name[..(MaxNameLength - suffix.Length)].TrimEnd()
                : fromCategory.Name;
            name = stem + suffix;
        }
    }
}
