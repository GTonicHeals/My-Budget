using FluentAssertions;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MyBudget.Tests.Infrastructure;
using MyBudget.Data;
using MyBudget.Features.Budgeting.Domain;
using MyBudget.Features.Sharing.Domain;
using MyBudget.Features.Sharing.Services;

namespace MyBudget.Tests.Api;

/// <summary>
/// Really deleting a joint LEDGER user through the same calls DeletePersonalData makes (EndForAccountDeletionAsync, then
/// UserManager.DeleteAsync) against the migrated schema: the delete succeeds, the partner's imported rows survive under the
/// partner, and the partner is told.
/// </summary>
public sealed class JointAccountDeletionTests : IDisposable
{
    private readonly ApiTestHost H = new(createSchema: true);

    public void Dispose() => H.Dispose();

    [Fact]
    public async Task Account_deletion_unwinds_then_deletes()
    {
        var j = await JointSeed.SeedActiveAsync(H, "jdel1");
        int pFood = 0, importedTx = 0, importedRec = 0;
        await H.SeedAsync(async db =>
        {
            pFood = await db.Categories.Where(c => c.UserId == j.Partner && c.Name == "P-Food").Select(c => c.Id).SingleAsync();
            var t = new Transaction { UserId = j.Partner, CategoryId = pFood, AmountMinor = 4_200, Date = new DateOnly(2026, 11, 3) };
            var r = new RecurringTransaction
            {
                UserId = j.Partner, CategoryId = pFood, AmountMinor = 1_000, Frequency = RecurrenceFrequency.Monthly,
                StartDate = new DateOnly(2026, 11, 1), NextDueDate = new DateOnly(2026, 12, 1), IsActive = true,
            };
            db.Transactions.Add(t);
            db.RecurringTransactions.Add(r);
            // Third-party shares in both directions, so the BudgetShare FKs are exercised on owner and member side.
            db.BudgetShares.Add(new BudgetShare { OwnerUserId = j.Ledger, MemberUserId = j.Stranger, Role = BudgetRole.Viewer, GrantedAt = DateTimeOffset.UnixEpoch });
            db.BudgetShares.Add(new BudgetShare { OwnerUserId = j.Stranger, MemberUserId = j.Ledger, Role = BudgetRole.Viewer, GrantedAt = DateTimeOffset.UnixEpoch });
            // The ledger's own data, which should cascade away.
            db.Transactions.Add(new Transaction { UserId = j.Ledger, CategoryId = j.GroceriesId, AmountMinor = 900, Date = new DateOnly(2026, 11, 4) });
            await db.SaveChangesAsync();
            importedTx = t.Id;
            importedRec = r.Id;
        });

        using (var scope = H.Services.CreateScope())
        {
            var joint = scope.ServiceProvider.GetRequiredService<IJointBudgetService>();
            (await joint.ImportTransactionsAsync(j.Partner, new DateOnly(2026, 11, 1))).Should().Be(1);
            (await joint.ImportRecurringAsync(j.Partner)).Should().Be(1);
        }

        using (var scope = H.Services.CreateScope())
        {
            var joint = scope.ServiceProvider.GetRequiredService<IJointBudgetService>();
            var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
            var ledgerUser = await users.FindByIdAsync(j.Ledger);
            await joint.EndForAccountDeletionAsync(j.Ledger);
            var result = await users.DeleteAsync(ledgerUser!);
            result.Succeeded.Should().BeTrue(string.Join("; ", result.Errors.Select(e => e.Description)));
        }

        (await H.QueryAsync(db => db.Users.AnyAsync(u => u.Id == j.Ledger))).Should().BeFalse();
        var tx = await H.QueryAsync(db => db.Transactions.SingleAsync(t => t.Id == importedTx));
        tx.UserId.Should().Be(j.Partner);
        tx.CategoryId.Should().Be(pFood);
        var rec = await H.QueryAsync(db => db.RecurringTransactions.SingleAsync(r => r.Id == importedRec));
        rec.UserId.Should().Be(j.Partner);
        (await H.QueryAsync(db => db.BudgetShares.AnyAsync(s => s.OwnerUserId == j.Ledger || s.MemberUserId == j.Ledger)))
            .Should().BeFalse();

        var notes = await H.QueryAsync(db => db.BudgetNotifications.Where(n => n.RecipientUserId == j.Partner).ToListAsync());
        notes.Should().ContainSingle(n => n.Kind == BudgetNotificationKind.JointLeft)
            .Which.ActorUserId.Should().BeNull();
    }
}
