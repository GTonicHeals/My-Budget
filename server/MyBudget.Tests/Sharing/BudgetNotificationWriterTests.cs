using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using MyBudget.Tests.Infrastructure;
using MyBudget.Data;
using MyBudget.Features.Budgeting.Domain;
using MyBudget.Features.Budgeting.Services;
using MyBudget.Features.Sharing.Domain;
using MyBudget.Features.Sharing.Services;

namespace MyBudget.Tests.Sharing;

/// <summary>Coalesced plan-change notifications written by the budgeting and category services.</summary>
public class BudgetNotificationWriterTests(SqliteInMemoryFixture fx) : IClassFixture<SqliteInMemoryFixture>
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 15, 12, 0, 0, TimeSpan.Zero);

    private sealed record Ctx(string L, string P, string T, FixedTimeProvider Clock, BudgetingService Budgets,
        CategoryService Categories, int GroceriesId);

    private BudgetNotificationWriter Writer(FixedTimeProvider clock) =>
        new(fx, clock, NullLogger<BudgetNotificationWriter>.Instance);

    private async Task<Ctx> SeedAsync(string prefix, bool active = true, bool tEditor = false)
    {
        var (l, p, t) = ($"{prefix}-L", $"{prefix}-P", $"{prefix}-T");
        var clock = new FixedTimeProvider(T0);
        int groceries;
        await using (var db = fx.NewContext())
        {
            db.Users.AddRange(TestData.User(l), TestData.User(p), TestData.User(t));
            db.BudgetShares.Add(new BudgetShare { OwnerUserId = l, MemberUserId = p, Role = BudgetRole.Editor, GrantedAt = T0 });
            if (tEditor)
                db.BudgetShares.Add(new BudgetShare { OwnerUserId = l, MemberUserId = t, Role = BudgetRole.Editor, GrantedAt = T0 });
            db.JointBudgets.Add(new JointBudget
            {
                LedgerUserId = l, PartnerUserId = p, ProposedByUserId = l,
                Status = active ? JointBudgetStatus.Active : JointBudgetStatus.Proposed, CreatedAt = T0,
            });
            var cat = new Category { UserId = l, Name = "Groceries", Kind = CategoryKind.Expense };
            db.Categories.Add(cat);
            await db.SaveChangesAsync();
            groceries = cat.Id;
        }
        var w = Writer(clock);
        return new Ctx(l, p, t, clock, new BudgetingService(fx, clock, w), new CategoryService(fx, w), groceries);
    }

    private async Task<List<BudgetNotification>> RowsAsync(string ledger)
    {
        await using var db = fx.NewContext();
        return await db.BudgetNotifications.Where(n => n.LedgerUserId == ledger).OrderBy(n => n.Id).ToListAsync();
    }

    [Fact]
    public async Task Partner_cap_change_notifies_ledger_user_with_old_and_new()
    {
        var c = await SeedAsync("n1");
        await c.Budgets.UpsertBudgetForOwnerAsync(c.L, c.L, c.GroceriesId, 2026, 12, 500m);
        c.Clock.Now = T0.AddHours(1);
        await c.Budgets.UpsertBudgetForOwnerAsync(c.P, c.L, c.GroceriesId, 2026, 12, 600m);

        var row = (await RowsAsync(c.L)).Single(n => n.RecipientUserId == c.L);
        row.ActorUserId.Should().Be(c.P);
        row.Kind.Should().Be(BudgetNotificationKind.CapChanged);
        row.OldMinor.Should().Be(50000);
        row.NewMinor.Should().Be(60000);
        row.Year.Should().Be(2026);
        row.Month.Should().Be(12);
        row.CategoryId.Should().Be(c.GroceriesId);
        row.CategoryName.Should().Be("Groceries");
    }

    [Fact]
    public async Task Ledger_user_change_notifies_partner()
    {
        var c = await SeedAsync("n2");
        await c.Budgets.UpsertBudgetForOwnerAsync(c.L, c.L, c.GroceriesId, 2026, 12, 500m);

        var row = (await RowsAsync(c.L)).Single();
        row.RecipientUserId.Should().Be(c.P);
        row.ActorUserId.Should().Be(c.L);
        row.OldMinor.Should().BeNull();
        row.NewMinor.Should().Be(50000);
    }

    [Fact]
    public async Task Coalesces_only_unread_same_key_within_ten_minutes()
    {
        var c = await SeedAsync("n3");
        await c.Budgets.UpsertBudgetForOwnerAsync(c.L, c.L, c.GroceriesId, 2026, 12, 500m);
        c.Clock.Now = T0.AddHours(1);
        await c.Budgets.UpsertBudgetForOwnerAsync(c.P, c.L, c.GroceriesId, 2026, 12, 600m);
        var t1 = c.Clock.Now;
        (await RowsAsync(c.L)).Count(n => n.RecipientUserId == c.L).Should().Be(1);

        c.Clock.Now = t1 + TimeSpan.FromMinutes(9) + TimeSpan.FromSeconds(59);
        await c.Budgets.UpsertBudgetForOwnerAsync(c.P, c.L, c.GroceriesId, 2026, 12, 650m);
        var rows = (await RowsAsync(c.L)).Where(n => n.RecipientUserId == c.L).ToList();
        rows.Should().ContainSingle();
        rows[0].NewMinor.Should().Be(65000);
        rows[0].OldMinor.Should().Be(50000);
        rows[0].CreatedAt.Should().Be(c.Clock.Now);
        var t2 = c.Clock.Now;

        c.Clock.Now = t2 + TimeSpan.FromMinutes(10) + TimeSpan.FromSeconds(1);
        await c.Budgets.UpsertBudgetForOwnerAsync(c.P, c.L, c.GroceriesId, 2026, 12, 700m);
        (await RowsAsync(c.L)).Count(n => n.RecipientUserId == c.L).Should().Be(2);

        await using (var db = fx.NewContext())
        {
            var latest = await db.BudgetNotifications.Where(n => n.LedgerUserId == c.L && n.RecipientUserId == c.L)
                .OrderByDescending(n => n.Id).FirstAsync();
            latest.ReadAt = c.Clock.Now;
            await db.SaveChangesAsync();
        }
        c.Clock.Now += TimeSpan.FromMinutes(1);
        await c.Budgets.UpsertBudgetForOwnerAsync(c.P, c.L, c.GroceriesId, 2026, 12, 710m);
        (await RowsAsync(c.L)).Count(n => n.RecipientUserId == c.L).Should().Be(3);

        // A different month never merges.
        await c.Budgets.UpsertBudgetForOwnerAsync(c.P, c.L, c.GroceriesId, 2027, 1, 100m);
        (await RowsAsync(c.L)).Count(n => n.RecipientUserId == c.L).Should().Be(4);
    }

    [Fact]
    public async Task Exactly_ten_minutes_still_coalesces()
    {
        var c = await SeedAsync("n3b");
        await c.Budgets.UpsertBudgetForOwnerAsync(c.P, c.L, c.GroceriesId, 2026, 12, 500m);
        c.Clock.Now = T0 + BudgetNotificationWriter.CoalesceWindow;
        await c.Budgets.UpsertBudgetForOwnerAsync(c.P, c.L, c.GroceriesId, 2026, 12, 550m);
        (await RowsAsync(c.L)).Should().ContainSingle();
    }

    [Fact]
    public async Task No_notification_without_active_joint_or_for_third_party_editor()
    {
        var proposed = await SeedAsync("n4a", active: false);
        await proposed.Budgets.UpsertBudgetForOwnerAsync(proposed.L, proposed.L, proposed.GroceriesId, 2026, 12, 500m);
        await proposed.Budgets.UpsertBudgetForOwnerAsync(proposed.P, proposed.L, proposed.GroceriesId, 2026, 12, 600m);
        (await RowsAsync(proposed.L)).Should().BeEmpty();

        var active = await SeedAsync("n4b", tEditor: true);
        (await active.Budgets.UpsertBudgetForOwnerAsync(active.T, active.L, active.GroceriesId, 2026, 12, 500m)).Should().BeTrue();
        (await RowsAsync(active.L)).Should().BeEmpty();
    }

    [Fact]
    public async Task Unchanged_cap_or_zero_copy_writes_nothing()
    {
        var c = await SeedAsync("n5");
        await c.Budgets.UpsertBudgetForOwnerAsync(c.L, c.L, c.GroceriesId, 2026, 12, 500m);
        c.Clock.Now = T0.AddHours(2);
        await c.Budgets.UpsertBudgetForOwnerAsync(c.P, c.L, c.GroceriesId, 2026, 12, 500m);
        await c.Budgets.UpsertBudgetForOwnerAsync(c.P, c.L, c.GroceriesId, 2027, 3, 0m); // clearing nothing
        await c.Budgets.CopyPreviousMonthForOwnerAsync(c.P, c.L, 2030, 5);               // nothing to copy
        (await RowsAsync(c.L)).Should().ContainSingle(); // only the first write
    }

    [Fact]
    public async Task Default_change_and_copy_previous_notify()
    {
        var c = await SeedAsync("n6");
        await c.Budgets.SetCategoryDefaultForOwnerAsync(c.P, c.L, c.GroceriesId, 300m);
        await c.Budgets.SetCategoryDefaultForOwnerAsync(c.P, c.L, c.GroceriesId, 300m); // unchanged
        var d = (await RowsAsync(c.L)).Single();
        d.Kind.Should().Be(BudgetNotificationKind.DefaultChanged);
        d.RecipientUserId.Should().Be(c.L);
        d.OldMinor.Should().Be(0);
        d.NewMinor.Should().Be(30000);
        d.CategoryName.Should().Be("Groceries");

        int dining;
        await using (var db = fx.NewContext())
        {
            var cat = new Category { UserId = c.L, Name = "Dining", Kind = CategoryKind.Expense };
            db.Categories.Add(cat);
            await db.SaveChangesAsync();
            dining = cat.Id;
            db.Budgets.Add(new Budget { UserId = c.L, CategoryId = dining, Year = 2026, Month = 10, LimitMinor = 7000 });
            await db.SaveChangesAsync();
        }
        (await c.Budgets.CopyPreviousMonthForOwnerAsync(c.P, c.L, 2026, 11)).Should().Be(1);
        var copy = (await RowsAsync(c.L)).Single(n => n.Kind == BudgetNotificationKind.CopiedPrevious);
        copy.Year.Should().Be(2026);
        copy.Month.Should().Be(11);
        copy.NewMinor.Should().Be(1);
        copy.RecipientUserId.Should().Be(c.L);
    }

    [Fact]
    public async Task Category_add_rename_archive_restore_notify_with_snapshots()
    {
        var c = await SeedAsync("n7");
        var created = await c.Categories.CreateAsync(c.L, "Dining", CategoryKind.Expense, actorUserId: c.P);
        var added = (await RowsAsync(c.L)).Single(n => n.Kind == BudgetNotificationKind.CategoryAdded);
        added.CategoryId.Should().Be(created.Id);
        added.CategoryName.Should().Be("Dining");
        added.RecipientUserId.Should().Be(c.L);
        added.ActorUserId.Should().Be(c.P);

        await c.Categories.UpdateAsync(c.L, created.Id, "Dining", null, null, actorUserId: c.P); // same name: nothing
        (await RowsAsync(c.L)).Should().ContainSingle();

        await c.Categories.UpdateAsync(c.L, created.Id, "Food", null, null, actorUserId: c.P);
        c.Clock.Now = T0.AddMinutes(1);
        await c.Categories.UpdateAsync(c.L, created.Id, "Meals", null, null, actorUserId: c.P);
        var renamed = (await RowsAsync(c.L)).Single(n => n.Kind == BudgetNotificationKind.CategoryRenamed);
        renamed.CategoryName.Should().Be("Dining");

        await c.Categories.ArchiveAsync(c.L, created.Id, actorUserId: c.P);
        await c.Categories.RestoreAsync(c.L, created.Id, actorUserId: c.L);
        var rows = await RowsAsync(c.L);
        rows.Single(n => n.Kind == BudgetNotificationKind.CategoryArchived).RecipientUserId.Should().Be(c.L);
        var restored = rows.Single(n => n.Kind == BudgetNotificationKind.CategoryRestored);
        restored.RecipientUserId.Should().Be(c.P); // the ledger user's own edit notifies the partner
        restored.ActorUserId.Should().Be(c.L);
    }

    [Fact]
    public async Task Coalescing_back_to_the_old_amount_deletes_the_row()
    {
        var c = await SeedAsync("n9");
        await c.Budgets.UpsertBudgetForOwnerAsync(c.L, c.L, c.GroceriesId, 2026, 12, 500m);
        c.Clock.Now = T0.AddHours(1);
        await c.Budgets.UpsertBudgetForOwnerAsync(c.P, c.L, c.GroceriesId, 2026, 12, 600m);
        c.Clock.Now += TimeSpan.FromMinutes(2);
        await c.Budgets.UpsertBudgetForOwnerAsync(c.P, c.L, c.GroceriesId, 2026, 12, 500m);

        (await RowsAsync(c.L)).Should().NotContain(n => n.RecipientUserId == c.L);
    }

    [Fact]
    public async Task Archive_or_restore_without_a_state_change_writes_nothing()
    {
        var c = await SeedAsync("n10");
        await c.Categories.RestoreAsync(c.L, c.GroceriesId, actorUserId: c.P);   // already active
        (await RowsAsync(c.L)).Should().BeEmpty();

        await c.Categories.ArchiveAsync(c.L, c.GroceriesId, actorUserId: c.P);
        await c.Categories.ArchiveAsync(c.L, c.GroceriesId, actorUserId: c.P);   // already archived
        (await RowsAsync(c.L)).Should().ContainSingle(n => n.Kind == BudgetNotificationKind.CategoryArchived);
    }

    [Fact]
    public async Task Cancellation_propagates_instead_of_being_logged_as_a_failure()
    {
        var c = await SeedAsync("n11");
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var act = () => Writer(c.Clock).NotifyPlanChangeAsync(
            new PlanChange(c.L, c.P, BudgetNotificationKind.CategoryAdded, c.GroceriesId, "Groceries"), cts.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
    }

    [Fact]
    public async Task Writer_failure_does_not_fail_the_cap_write()
    {
        var c = await SeedAsync("n8");
        var broken = Substitute.For<IDbContextFactory<AppDbContext>>();
        broken.CreateDbContextAsync(Arg.Any<CancellationToken>())
            .Returns<AppDbContext>(_ => throw new InvalidOperationException("boom"));
        var sut = new BudgetingService(fx, c.Clock,
            new BudgetNotificationWriter(broken, c.Clock, NullLogger<BudgetNotificationWriter>.Instance));

        (await sut.UpsertBudgetForOwnerAsync(c.P, c.L, c.GroceriesId, 2026, 12, 500m)).Should().BeTrue();

        await using var db = fx.NewContext();
        (await db.Budgets.AnyAsync(b => b.UserId == c.L && b.CategoryId == c.GroceriesId && b.LimitMinor == 50000)).Should().BeTrue();
    }
}
