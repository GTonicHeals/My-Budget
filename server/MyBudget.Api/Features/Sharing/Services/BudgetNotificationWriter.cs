using Microsoft.EntityFrameworkCore;
using MyBudget.Data;
using MyBudget.Features.Sharing.Domain;

namespace MyBudget.Features.Sharing.Services;

/// <summary>A plan change made on a ledger, to be announced to the other joint partner.</summary>
public sealed record PlanChange(
    string LedgerUserId, string ActorUserId, BudgetNotificationKind Kind,
    int? CategoryId = null, string? CategoryName = null, int? Year = null, int? Month = null,
    long? OldMinor = null, long? NewMinor = null);

public interface IBudgetNotificationWriter
{
    /// <summary>Notifies the other partner of a plan change. Never throws: a failed write must not fail the finance write.</summary>
    Task NotifyPlanChangeAsync(PlanChange change, CancellationToken ct = default);
}

/// <summary>
/// Writes plan-change <see cref="BudgetNotification"/>s. Only when the ledger is in an Active joint budget and the
/// actor is one of the two partners; the recipient is the other partner. An unread notification with the same
/// (recipient, kind, category, year, month) younger than <see cref="CoalesceWindow"/> is updated in place.
/// </summary>
public sealed class BudgetNotificationWriter(
    IDbContextFactory<AppDbContext> dbFactory, TimeProvider clock, ILogger<BudgetNotificationWriter> logger)
    : IBudgetNotificationWriter
{
    public static readonly TimeSpan CoalesceWindow = TimeSpan.FromMinutes(10);

    public async Task NotifyPlanChangeAsync(PlanChange change, CancellationToken ct = default)
    {
        try
        {
            await using var db = await dbFactory.CreateDbContextAsync(ct);
            var joint = await JointLedger.FindActiveByLedgerAsync(db, change.LedgerUserId, ct);
            if (joint is null)
                return;

            string recipient;
            if (change.ActorUserId == joint.LedgerUserId)
                recipient = joint.PartnerUserId;
            else if (change.ActorUserId == joint.PartnerUserId)
                recipient = joint.LedgerUserId;
            else
                return;

            var now = clock.GetUtcNow();
            var cutoff = now - CoalesceWindow;
            var candidates = await db.BudgetNotifications
                .Where(n => n.RecipientUserId == recipient && n.ReadAt == null && n.Kind == change.Kind
                            && n.CategoryId == change.CategoryId && n.Year == change.Year && n.Month == change.Month)
                .ToListAsync(ct);
            var existing = candidates.OrderByDescending(n => n.CreatedAt).FirstOrDefault(n => n.CreatedAt >= cutoff);

            if (existing is not null && existing.OldMinor is not null && existing.OldMinor == change.NewMinor)
            {
                // Changed and changed back inside the window: there is nothing left to announce.
                db.BudgetNotifications.Remove(existing);
            }
            else if (existing is not null)
            {
                existing.NewMinor = change.NewMinor;
                existing.CreatedAt = now;
                existing.ActorUserId = change.ActorUserId;
            }
            else
            {
                db.BudgetNotifications.Add(new BudgetNotification
                {
                    RecipientUserId = recipient,
                    ActorUserId = change.ActorUserId,
                    LedgerUserId = joint.LedgerUserId,
                    Kind = change.Kind,
                    CategoryId = change.CategoryId,
                    CategoryName = change.CategoryName is { Length: > 50 } n ? n[..50] : change.CategoryName,
                    Year = change.Year,
                    Month = change.Month,
                    OldMinor = change.OldMinor,
                    NewMinor = change.NewMinor,
                    CreatedAt = now,
                });
            }
            await db.SaveChangesAsync(ct);
        }
        catch (OperationCanceledException)
        {
            throw;   // the request was aborted; not a write failure worth an error log
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Budget notification failed for ledger kind {Kind}", change.Kind);
        }
    }
}
