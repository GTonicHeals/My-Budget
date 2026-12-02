using Microsoft.EntityFrameworkCore;
using MyBudget.Data;
using MyBudget.Features.Sharing.Domain;

namespace MyBudget.Features.Sharing.Services;

/// <summary>DbContext-level joint-budget lookups, usable by services without extra constructor dependencies.</summary>
public static class JointLedger
{
    /// <summary>
    /// The ledger user when <paramref name="userId"/> is the Active partner AND still holds an Editor (or Owner)
    /// <see cref="BudgetShare"/> on that ledger; otherwise <paramref name="userId"/>. The share check is the
    /// authorisation: a partner the ledger demoted to Viewer (or whose share was revoked) falls back to self, so
    /// every surface that defaults through this resolver stops writing to the ledger.
    /// </summary>
    public static async Task<string> ResolveLedgerAsync(AppDbContext db, string userId, CancellationToken ct)
    {
        var ledger = await db.JointBudgets.AsNoTracking()
            .Where(j => j.PartnerUserId == userId && j.Status == JointBudgetStatus.Active
                && db.BudgetShares.Any(s => s.OwnerUserId == j.LedgerUserId && s.MemberUserId == userId
                    && (s.Role == BudgetRole.Editor || s.Role == BudgetRole.Owner)))
            .Select(j => j.LedgerUserId)
            .FirstOrDefaultAsync(ct);
        return ledger ?? userId;
    }

    /// <summary>The joint row (any status) the user is on, either side.</summary>
    public static Task<JointBudget?> FindAsync(AppDbContext db, string userId, CancellationToken ct) =>
        db.JointBudgets.AsNoTracking()
            .FirstOrDefaultAsync(j => j.LedgerUserId == userId || j.PartnerUserId == userId, ct);

    /// <summary>The Active joint row the user is on, either side.</summary>
    public static Task<JointBudget?> FindActiveAsync(AppDbContext db, string userId, CancellationToken ct) =>
        db.JointBudgets.AsNoTracking()
            .FirstOrDefaultAsync(j => j.Status == JointBudgetStatus.Active
                && (j.LedgerUserId == userId || j.PartnerUserId == userId), ct);

    /// <summary>The Active joint row whose ledger is <paramref name="ledgerUserId"/>.</summary>
    public static Task<JointBudget?> FindActiveByLedgerAsync(AppDbContext db, string ledgerUserId, CancellationToken ct) =>
        db.JointBudgets.AsNoTracking()
            .FirstOrDefaultAsync(j => j.LedgerUserId == ledgerUserId && j.Status == JointBudgetStatus.Active, ct);
}
