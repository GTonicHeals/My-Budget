using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MyBudget.Features.Budgeting.Domain;
using MyBudget.Features.Debts.Domain;
using MyBudget.Features.Savings.Domain;
using MyBudget.Features.Sharing.Domain;
using MyBudget.Tests.Infrastructure;

namespace MyBudget.Tests.Sharing;

public class JointBudgetSchemaTests
{
    private static async Task SeedUsers(SqliteInMemoryFixture fx, params string[] ids)
    {
        await using var ctx = fx.NewContext();
        foreach (var id in ids) ctx.Users.Add(TestData.User(id));
        await ctx.SaveChangesAsync();
    }

    private static JointBudget Joint(string ledger, string partner, string proposedBy) => new()
    {
        LedgerUserId = ledger,
        PartnerUserId = partner,
        ProposedByUserId = proposedBy,
        Status = JointBudgetStatus.Proposed,
        CreatedAt = DateTimeOffset.UtcNow,
    };

    [Fact]
    public async Task JointBudget_round_trips_status_and_timestamps()
    {
        using var fx = new SqliteInMemoryFixture();
        await SeedUsers(fx, "rt-a", "rt-b");
        int id;
        await using (var ctx = fx.NewContext())
        {
            var j = Joint("rt-a", "rt-b", "rt-b");
            ctx.JointBudgets.Add(j);
            await ctx.SaveChangesAsync();
            id = j.Id;
        }
        await using var read = fx.NewContext();
        var loaded = await read.JointBudgets.SingleAsync(x => x.Id == id);
        loaded.Status.Should().Be(JointBudgetStatus.Proposed);
        loaded.AcceptedAt.Should().BeNull();
        loaded.ProposedByUserId.Should().Be("rt-b");
    }

    [Fact]
    public async Task Second_joint_budget_with_same_budget_owner_violates_unique_index()
    {
        using var fx = new SqliteInMemoryFixture();
        await SeedUsers(fx, "ul-a", "ul-b", "ul-c");
        await using var ctx = fx.NewContext();
        ctx.JointBudgets.Add(Joint("ul-a", "ul-b", "ul-a"));
        ctx.JointBudgets.Add(Joint("ul-a", "ul-c", "ul-a"));
        var act = () => ctx.SaveChangesAsync();
        await act.Should().ThrowAsync<DbUpdateException>();
    }

    [Fact]
    public async Task Second_joint_budget_with_same_partner_violates_unique_index()
    {
        using var fx = new SqliteInMemoryFixture();
        await SeedUsers(fx, "up-a", "up-b", "up-c");
        await using var ctx = fx.NewContext();
        ctx.JointBudgets.Add(Joint("up-a", "up-c", "up-a"));
        ctx.JointBudgets.Add(Joint("up-b", "up-c", "up-b"));
        var act = () => ctx.SaveChangesAsync();
        await act.Should().ThrowAsync<DbUpdateException>();
    }

    [Fact]
    public async Task Deleting_a_user_cascades_joint_rows_and_their_notifications()
    {
        using var fx = new SqliteInMemoryFixture();
        await SeedUsers(fx, "cd-a", "cd-b");
        await using (var ctx = fx.NewContext())
        {
            ctx.JointBudgets.Add(Joint("cd-a", "cd-b", "cd-a"));
            ctx.BudgetNotifications.Add(new BudgetNotification
            {
                RecipientUserId = "cd-b",
                LedgerUserId = "cd-a",
                Kind = BudgetNotificationKind.JointProposed,
                CreatedAt = DateTimeOffset.UtcNow,
            });
            await ctx.SaveChangesAsync();
        }
        await using (var ctx = fx.NewContext())
        {
            ctx.Users.Remove(await ctx.Users.SingleAsync(u => u.Id == "cd-b"));
            await ctx.SaveChangesAsync();
        }
        await using var read = fx.NewContext();
        (await read.JointBudgets.CountAsync(j => j.PartnerUserId == "cd-b" || j.LedgerUserId == "cd-a")).Should().Be(0);
        (await read.BudgetNotifications.CountAsync(n => n.RecipientUserId == "cd-b")).Should().Be(0);
    }

    [Fact]
    public async Task Notification_actor_and_recurring_creator_are_set_null_on_user_delete()
    {
        using var fx = new SqliteInMemoryFixture();
        await SeedUsers(fx, "sn-a", "sn-b");
        int notifId, recId;
        await using (var ctx = fx.NewContext())
        {
            var cat = new Category { UserId = "sn-a", Name = "Rent" };
            ctx.Categories.Add(cat);
            await ctx.SaveChangesAsync();
            var n = new BudgetNotification
            {
                RecipientUserId = "sn-a",
                ActorUserId = "sn-b",
                LedgerUserId = "sn-a",
                Kind = BudgetNotificationKind.CapChanged,
                CreatedAt = DateTimeOffset.UtcNow,
            };
            var r = new RecurringTransaction
            {
                UserId = "sn-a",
                CategoryId = cat.Id,
                AmountMinor = 100,
                StartDate = new DateOnly(2026, 1, 1),
                NextDueDate = new DateOnly(2026, 2, 1),
                CreatedByUserId = "sn-b",
            };
            ctx.BudgetNotifications.Add(n);
            ctx.RecurringTransactions.Add(r);
            await ctx.SaveChangesAsync();
            notifId = n.Id;
            recId = r.Id;
        }
        await using (var ctx = fx.NewContext())
        {
            ctx.Users.Remove(await ctx.Users.SingleAsync(u => u.Id == "sn-b"));
            await ctx.SaveChangesAsync();
        }
        await using var read = fx.NewContext();
        (await read.BudgetNotifications.SingleAsync(x => x.Id == notifId)).ActorUserId.Should().BeNull();
        (await read.RecurringTransactions.SingleAsync(x => x.Id == recId)).CreatedByUserId.Should().BeNull();
    }

    [Fact]
    public async Task Imported_tags_round_trip_and_category_delete_sets_null()
    {
        using var fx = new SqliteInMemoryFixture();
        await SeedUsers(fx, "im-a");
        int catId, txId, recId;
        await using (var ctx = fx.NewContext())
        {
            var ledgerCat = new Category { UserId = "im-a", Name = "Ledger" };
            var origCat = new Category { UserId = "im-a", Name = "Original" };
            ctx.Categories.AddRange(ledgerCat, origCat);
            await ctx.SaveChangesAsync();
            catId = origCat.Id;
            var t = new Transaction
            {
                UserId = "im-a", CategoryId = ledgerCat.Id, AmountMinor = 5, Date = new DateOnly(2026, 3, 1),
                ImportedViaJointBudgetId = 42, ImportedFromCategoryId = catId,
            };
            var r = new RecurringTransaction
            {
                UserId = "im-a", CategoryId = ledgerCat.Id, AmountMinor = 5,
                StartDate = new DateOnly(2026, 1, 1), NextDueDate = new DateOnly(2026, 2, 1),
                ImportedViaJointBudgetId = 42, ImportedFromCategoryId = catId,
            };
            ctx.Transactions.Add(t);
            ctx.RecurringTransactions.Add(r);
            await ctx.SaveChangesAsync();
            txId = t.Id; recId = r.Id;
        }
        await using (var ctx = fx.NewContext())
        {
            var t = await ctx.Transactions.SingleAsync(x => x.Id == txId);
            t.ImportedViaJointBudgetId.Should().Be(42);
            t.ImportedFromCategoryId.Should().Be(catId);
            ctx.Categories.Remove(await ctx.Categories.SingleAsync(c => c.Id == catId));
            await ctx.SaveChangesAsync();
        }
        await using var read = fx.NewContext();
        var t2 = await read.Transactions.SingleAsync(x => x.Id == txId);
        t2.ImportedFromCategoryId.Should().BeNull();
        t2.ImportedViaJointBudgetId.Should().Be(42);
        (await read.RecurringTransactions.SingleAsync(x => x.Id == recId)).ImportedFromCategoryId.Should().BeNull();
    }

    [Fact]
    public async Task Deleting_joint_budget_leaves_imported_via_tag_because_it_has_no_foreign_key()
    {
        // The tag is deliberately not an FK: leaving a joint budget sends the rows back first, then deletes the
        // joint budget row. Pinned so a later change to add an FK (and SetNull) is a conscious one.
        using var fx = new SqliteInMemoryFixture();
        await SeedUsers(fx, "dj-a", "dj-b");
        int jointId, txId;
        await using (var ctx = fx.NewContext())
        {
            var cat = new Category { UserId = "dj-a", Name = "Ledger" };
            var joint = Joint("dj-a", "dj-b", "dj-a");
            ctx.Categories.Add(cat);
            ctx.JointBudgets.Add(joint);
            await ctx.SaveChangesAsync();
            var t = new Transaction
            {
                UserId = "dj-a", CategoryId = cat.Id, AmountMinor = 5, Date = new DateOnly(2026, 3, 1),
                ImportedViaJointBudgetId = joint.Id,
            };
            ctx.Transactions.Add(t);
            await ctx.SaveChangesAsync();
            jointId = joint.Id; txId = t.Id;
        }
        await using (var del = fx.NewContext())
            await del.JointBudgets.Where(j => j.Id == jointId).ExecuteDeleteAsync();

        await using var read = fx.NewContext();
        (await read.Transactions.SingleAsync(x => x.Id == txId)).ImportedViaJointBudgetId.Should().Be(jointId);
    }

    [Fact]
    public async Task Deleting_user_cascades_sharing_rows()
    {
        using var fx = new SqliteInMemoryFixture();
        await SeedUsers(fx, "u", "owner", "other");
        int goalId, debtId, contributionId;
        await using (var ctx = fx.NewContext())
        {
            // "u" is a budget share member and owner, a goal and debt member, a joint partner,
            // an invitation inviter, a notification recipient and a notification actor.
            var goal = new SavingsAccount { UserId = "owner", Name = "Trip" };
            var debt = new Debt { UserId = "owner", Name = "Card", OriginalPrincipalMinor = 100, CurrentBalanceMinor = 100 };
            ctx.SavingsAccounts.Add(goal);
            ctx.Debts.Add(debt);
            await ctx.SaveChangesAsync();
            goalId = goal.Id; debtId = debt.Id;

            var contribution = new SavingsContribution
            {
                UserId = "owner", SavingsAccountId = goalId, AmountMinor = 10, Date = new DateOnly(2026, 1, 1),
                Source = SavingsContributionSource.Manual, LedgerUserId = "u",
            };
            ctx.SavingsContributions.Add(contribution);
            ctx.BudgetShares.AddRange(
                new BudgetShare { OwnerUserId = "owner", MemberUserId = "u", Role = BudgetRole.Viewer, GrantedAt = DateTimeOffset.UtcNow },
                new BudgetShare { OwnerUserId = "u", MemberUserId = "other", Role = BudgetRole.Editor, GrantedAt = DateTimeOffset.UtcNow });
            ctx.SavingsAccountMembers.Add(new SavingsAccountMember { SavingsAccountId = goalId, UserId = "u", GrantedAt = DateTimeOffset.UtcNow });
            ctx.DebtMembers.Add(new DebtMember { DebtId = debtId, UserId = "u", GrantedAt = DateTimeOffset.UtcNow });
            ctx.JointBudgets.Add(Joint("owner", "u", "owner"));
            ctx.BudgetInvitations.Add(new BudgetInvitation
            {
                Id = Guid.NewGuid(), InviterUserId = "u", InviteeEmail = "x@example.test", TokenHash = "h1",
                CreatedAt = DateTimeOffset.UtcNow, ExpiresAt = DateTimeOffset.UtcNow.AddDays(7),
            });
            ctx.BudgetNotifications.AddRange(
                new BudgetNotification { RecipientUserId = "u", LedgerUserId = "owner", Kind = BudgetNotificationKind.JointProposed, CreatedAt = DateTimeOffset.UtcNow },
                new BudgetNotification { RecipientUserId = "owner", ActorUserId = "u", LedgerUserId = "owner", Kind = BudgetNotificationKind.CapChanged, CreatedAt = DateTimeOffset.UtcNow });
            await ctx.SaveChangesAsync();
            contributionId = contribution.Id;
        }
        await using (var ctx = fx.NewContext())
        {
            ctx.Users.Remove(await ctx.Users.SingleAsync(x => x.Id == "u"));
            await ctx.SaveChangesAsync();
        }

        await using var read = fx.NewContext();
        (await read.BudgetShares.CountAsync(s => s.OwnerUserId == "u" || s.MemberUserId == "u")).Should().Be(0);
        (await read.SavingsAccountMembers.CountAsync(m => m.UserId == "u")).Should().Be(0);
        (await read.DebtMembers.CountAsync(m => m.UserId == "u")).Should().Be(0);
        (await read.JointBudgets.CountAsync()).Should().Be(0);
        (await read.BudgetInvitations.CountAsync(i => i.InviterUserId == "u")).Should().Be(0);
        (await read.BudgetNotifications.CountAsync(n => n.RecipientUserId == "u")).Should().Be(0);
        (await read.BudgetNotifications.SingleAsync()).ActorUserId.Should().BeNull();
        (await read.SavingsContributions.SingleAsync(c => c.Id == contributionId)).LedgerUserId.Should().BeNull();
        // The goal's owner survives, and so does the goal.
        (await read.SavingsAccounts.CountAsync(g => g.Id == goalId)).Should().Be(1);
    }

    [Fact]
    public async Task Deleting_goal_and_debt_cascades_their_member_rows()
    {
        using var fx = new SqliteInMemoryFixture();
        await SeedUsers(fx, "owner", "member");
        await using (var ctx = fx.NewContext())
        {
            var goal = new SavingsAccount { UserId = "owner", Name = "Trip" };
            var debt = new Debt { UserId = "owner", Name = "Card", OriginalPrincipalMinor = 100, CurrentBalanceMinor = 100 };
            goal.Members = [new SavingsAccountMember { UserId = "member", GrantedAt = DateTimeOffset.UtcNow }];
            debt.Members = [new DebtMember { UserId = "member", GrantedAt = DateTimeOffset.UtcNow }];
            ctx.SavingsAccounts.Add(goal);
            ctx.Debts.Add(debt);
            await ctx.SaveChangesAsync();
        }
        await using (var del = fx.NewContext())
        {
            await del.SavingsAccounts.ExecuteDeleteAsync();
            await del.Debts.ExecuteDeleteAsync();
        }
        await using var read = fx.NewContext();
        (await read.SavingsAccountMembers.CountAsync()).Should().Be(0);
        (await read.DebtMembers.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task Share_and_membership_keys_are_unique_per_pair()
    {
        using var fx = new SqliteInMemoryFixture();
        await SeedUsers(fx, "owner", "member");
        await using var ctx = fx.NewContext();
        ctx.BudgetShares.Add(new BudgetShare { OwnerUserId = "owner", MemberUserId = "member", GrantedAt = DateTimeOffset.UtcNow });
        await ctx.SaveChangesAsync();

        await using var dup = fx.NewContext();
        dup.BudgetShares.Add(new BudgetShare { OwnerUserId = "owner", MemberUserId = "member", GrantedAt = DateTimeOffset.UtcNow });
        var act = () => dup.SaveChangesAsync();
        await act.Should().ThrowAsync<DbUpdateException>();
    }

    [Fact]
    public async Task Invitation_token_hash_is_unique()
    {
        using var fx = new SqliteInMemoryFixture();
        await SeedUsers(fx, "owner");
        await using var ctx = fx.NewContext();
        BudgetInvitation Invite(string email) => new()
        {
            Id = Guid.NewGuid(), InviterUserId = "owner", InviteeEmail = email, TokenHash = "same",
            CreatedAt = DateTimeOffset.UtcNow, ExpiresAt = DateTimeOffset.UtcNow.AddDays(7),
        };
        ctx.BudgetInvitations.AddRange(Invite("a@example.test"), Invite("b@example.test"));
        var act = () => ctx.SaveChangesAsync();
        await act.Should().ThrowAsync<DbUpdateException>();
    }

    [Fact]
    public void Role_and_status_enums_keep_their_stored_values()
    {
        ((int)BudgetRole.Viewer).Should().Be(0);
        ((int)BudgetRole.Editor).Should().Be(1);
        ((int)BudgetRole.Owner).Should().Be(2);
        ((int)SavingsAccountRole.Editor).Should().Be(1);
        ((int)DebtRole.Editor).Should().Be(1);
        ((int)JointBudgetStatus.Active).Should().Be(1);
        ((int)BudgetNotificationKind.JointLeft).Should().Be(10);
        ((int)ResourceType.Budget).Should().Be(1);
    }

    [Fact]
    public void Model_has_no_pending_changes()
    {
        using var fx = new SqliteInMemoryFixture();
        using var ctx = fx.NewContext();
        ctx.Database.HasPendingModelChanges().Should().BeFalse();
    }
}
