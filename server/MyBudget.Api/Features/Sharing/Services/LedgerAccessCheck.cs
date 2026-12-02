using Microsoft.EntityFrameworkCore;
using MyBudget.Data;
using MyBudget.Features.Budgeting.Dtos;
using MyBudget.Features.Sharing.Domain;

namespace MyBudget.Features.Sharing.Services;

/// <summary>
/// The one role check behind every viewer-aware read and write of another user's budget. The owner holds no
/// share row and always has Edit; a share member's role decides the rest. Checked on every request, so a
/// revoked or demoted share takes effect immediately.
/// </summary>
public static class LedgerAccessCheck
{
    public static async Task<LedgerAccess> GetAsync(
        AppDbContext db, string callerUserId, string ownerUserId, CancellationToken ct)
    {
        if (callerUserId == ownerUserId)
            return LedgerAccess.Edit;
        var role = await db.BudgetShares
            .Where(s => s.OwnerUserId == ownerUserId && s.MemberUserId == callerUserId)
            .Select(s => (BudgetRole?)s.Role)
            .FirstOrDefaultAsync(ct);
        return role switch
        {
            BudgetRole.Editor or BudgetRole.Owner => LedgerAccess.Edit,
            BudgetRole.Viewer => LedgerAccess.Read,
            _ => LedgerAccess.None,
        };
    }
}
