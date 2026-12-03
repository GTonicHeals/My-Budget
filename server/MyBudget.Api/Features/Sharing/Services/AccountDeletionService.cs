using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using MyBudget.Common;
using MyBudget.Data;
using MyBudget.Features.Budgeting.Services;
using MyBudget.Features.Savings.Domain;

namespace MyBudget.Features.Sharing.Services;

/// <summary>
/// Deletes an account (DeletePersonalData) without changing anything a surviving user sees. The cascade on the user's
/// rows would otherwise take history from goals and debts other people own and move other people's Checking, so before
/// Identity's delete it:
/// <list type="number">
/// <item>ends any joint budget (<see cref="JointBudgetService.EndForAccountDeletionAsync(AppDbContext, string, DateTimeOffset, CancellationToken)"/>),
/// sending the partner's imported rows back;</item>
/// <item>re-files the user's contributions and payments on goals and debts someone else owns to that owner, so the
/// owner's balance still equals the sum of the history;</item>
/// <item>turns every surviving allocation leg that drew on the deleted user's Checking into a plain deposit (Manual, no
/// ledger): that Checking is going away, so for the survivor the money came from outside, and no survivor's Checking
/// starts counting it;</item>
/// <item>offsets allocation legs that go with the user's own goals but drew on a survivor's Checking with an expense
/// variance on that survivor's ledger: that money did leave their Checking, so it must not come back when the leg goes.</item>
/// </list>
/// All of it, and the Identity delete, run in one DB transaction on the request's context (the one Identity's store uses),
/// so a failed delete leaves everything as it was.
/// </summary>
public sealed class AccountDeletionService(
    AppDbContext db,
    UserManager<AppUser> users,
    TimeProvider clock,
    ILogger<AccountDeletionService> logger)
{
    public async Task<IdentityResult> DeleteAsync(AppUser user, CancellationToken ct = default)
    {
        var userId = user.Id;
        var now = clock.GetUtcNow();

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var jointId = await JointBudgetService.EndForAccountDeletionAsync(db, userId, now, ct);
        await KeepSurvivorsWholeAsync(userId, now, ct);

        var result = await users.DeleteAsync(user);
        if (!result.Succeeded)
        {
            await tx.RollbackAsync(ct);
            return result;
        }
        await tx.CommitAsync(ct);

        if (jointId is { } id)
            logger.LogInformation("Joint budget {JointBudgetId} {Action}", id, "ended by account deletion");
        return result;
    }

    private async Task KeepSurvivorsWholeAsync(string userId, DateTimeOffset now, CancellationToken ct)
    {
        // Allocation legs that go with the user's own goals but drew on someone else's Checking: that money stays spent.
        var lostBySurvivor = await db.SavingsContributions
            .Where(c => c.SavingsAccount.UserId == userId && c.Source == SavingsContributionSource.IncomeAllocation
                        && (c.LedgerUserId ?? c.UserId) != userId)
            .GroupBy(c => c.LedgerUserId ?? c.UserId)
            .Select(g => new { Ledger = g.Key, Minor = g.Sum(c => c.AmountMinor) })
            .ToListAsync(ct);
        foreach (var lost in lostBySurvivor)
        {
            // Dated on the survivor's own calendar: it is their ledger.
            var today = await UserCalendar.TodayAsync(db, clock, lost.Ledger, ct);
            await TransactionService.AddReconciliationVarianceAsync(db, lost.Ledger, -lost.Minor, today, now, ct);
        }

        // Surviving allocation legs that drew on the deleted user's Checking (filed by them, or by a partner in their
        // joint ledger): money from outside now, on no one's Checking.
        foreach (var c in await db.SavingsContributions
                     .Where(c => c.SavingsAccount.UserId != userId && c.Source == SavingsContributionSource.IncomeAllocation
                                 && (c.LedgerUserId ?? c.UserId) == userId)
                     .ToListAsync(ct))
        {
            c.Source = SavingsContributionSource.Manual;
            c.LedgerUserId = null;
            c.SourceTransactionId = null;
        }

        // The user's rows on goals and debts someone else owns go to that owner, so the history stays whole.
        foreach (var c in await db.SavingsContributions.Include(c => c.SavingsAccount)
                     .Where(c => c.UserId == userId && c.SavingsAccount.UserId != userId)
                     .ToListAsync(ct))
            c.UserId = c.SavingsAccount.UserId;
        foreach (var p in await db.DebtPayments.Include(p => p.Debt)
                     .Where(p => p.UserId == userId && p.Debt.UserId != userId)
                     .ToListAsync(ct))
            p.UserId = p.Debt.UserId;

        await db.SaveChangesAsync(ct);
    }
}
