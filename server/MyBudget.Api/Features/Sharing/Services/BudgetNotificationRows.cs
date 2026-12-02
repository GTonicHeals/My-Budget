using MyBudget.Data;
using MyBudget.Features.Sharing.Domain;

namespace MyBudget.Features.Sharing.Services;

/// <summary>Builders for <see cref="BudgetNotification"/> rows. Rows are added to the caller's context, so they commit
/// atomically with the change that caused them (no SaveChanges here).</summary>
public static class BudgetNotificationRows
{
    /// <summary>A joint lifecycle event (proposed / accepted / declined / left) for <paramref name="recipientUserId"/>. Never coalesced.</summary>
    public static void AddJointEvent(AppDbContext db, string recipientUserId, string actorUserId,
        string ledgerUserId, BudgetNotificationKind kind, DateTimeOffset now) =>
        db.BudgetNotifications.Add(new BudgetNotification
        {
            RecipientUserId = recipientUserId,
            ActorUserId = actorUserId,
            LedgerUserId = ledgerUserId,
            Kind = kind,
            CreatedAt = now,
        });
}
