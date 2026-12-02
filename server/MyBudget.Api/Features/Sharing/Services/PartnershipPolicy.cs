using Microsoft.EntityFrameworkCore;
using MyBudget.Data;

namespace MyBudget.Features.Sharing.Services;

/// <summary>
/// Decides whether two users are already family members of each other: the gate for direct, no-email
/// grants from the Family hub. A partnership exists when the member already shares <em>something</em>
/// with the owner: a budget share, or co-management of one of the owner's savings goals or debts. Only
/// these rows decide it, nothing social. Anyone else must go through the email-confirmed invitation
/// flow, so a direct grant can never hand resources to a stranger without an auditable accept step.
/// </summary>
internal static class PartnershipPolicy
{
    public static async Task<bool> IsConfirmedPartnerAsync(
        AppDbContext db, string ownerUserId, string memberUserId, CancellationToken ct)
    {
        if (await db.BudgetShares.AnyAsync(
                s => s.OwnerUserId == ownerUserId && s.MemberUserId == memberUserId, ct))
            return true;

        if (await db.SavingsAccountMembers.AnyAsync(
                m => m.UserId == memberUserId
                     && db.SavingsAccounts.Any(a => a.Id == m.SavingsAccountId && a.UserId == ownerUserId), ct))
            return true;

        return await db.DebtMembers.AnyAsync(
            m => m.UserId == memberUserId
                 && db.Debts.Any(d => d.Id == m.DebtId && d.UserId == ownerUserId), ct);
    }
}
