using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using MyBudget.Tests.Infrastructure;
using MyBudget.Features.Budgeting.Domain;
using MyBudget.Features.Budgeting.Dtos;
using MyBudget.Features.Budgeting.Services;
using MyBudget.Features.Savings.Domain;
using MyBudget.Features.Sharing.Domain;
using MyBudget.Features.Sharing.Services;

namespace MyBudget.Tests.Sharing;

/// <summary>
/// Joint household lifecycle: propose / accept / decline / cancel / leave, bringing recurring items and
/// transactions into the ledger, and sending the tagged ones back on leave or budget-revoke.
/// </summary>
public class JointBudgetServiceTests(SqliteInMemoryFixture fx) : IClassFixture<SqliteInMemoryFixture>
{
    private static readonly DateTimeOffset Now = new(2026, 11, 15, 12, 0, 0, TimeSpan.Zero);

    private JointBudgetService Sut() => new(fx, new FixedTimeProvider(Now), NullLogger<JointBudgetService>.Instance);

    private BudgetingService Budgeting() => new(fx, new FixedTimeProvider(Now),
        new BudgetNotificationWriter(fx, new FixedTimeProvider(Now), NullLogger<BudgetNotificationWriter>.Instance));

    private SharingService Sharing() => new(fx, new FakeUserLookup(), new FakeEmailSender(),
        NullLogger<SharingService>.Instance, new FixedTimeProvider(Now));

    /// <summary>Users L (ledger, "Alex"), P (partner, "Sam"), T (a second partner of P), S (stranger).
    /// Shares: L→P Viewer (so L/P are confirmed partners) and P→T Viewer.</summary>
    private async Task<(string L, string P, string T, string S)> SeedUsers(string prefix,
        BudgetRole? lToP = BudgetRole.Viewer, bool pToL = false)
    {
        var (l, p, t, s) = ($"{prefix}-L", $"{prefix}-P", $"{prefix}-T", $"{prefix}-S");
        await using var db = fx.NewContext();
        var lu = TestData.User(l); lu.DisplayName = "Alex";
        var pu = TestData.User(p); pu.DisplayName = "Sam";
        db.Users.AddRange(lu, pu, TestData.User(t), TestData.User(s));
        if (lToP is { } role)
            db.BudgetShares.Add(new BudgetShare { OwnerUserId = l, MemberUserId = p, Role = role, GrantedAt = Now });
        if (pToL)
            db.BudgetShares.Add(new BudgetShare { OwnerUserId = p, MemberUserId = l, Role = BudgetRole.Viewer, GrantedAt = Now });
        db.BudgetShares.Add(new BudgetShare { OwnerUserId = p, MemberUserId = t, Role = BudgetRole.Viewer, GrantedAt = Now });
        await db.SaveChangesAsync();
        return (l, p, t, s);
    }

    /// <summary>Seeded users with an Active joint (L ledger, P partner) formed through the service.</summary>
    private async Task<(string L, string P, string T, string S)> SeedActive(string prefix)
    {
        var u = await SeedUsers(prefix);
        (await Sut().ProposeAsync(u.L, u.P, useMyBudget: true)).Should().Be(JointActionStatus.Ok);
        (await Sut().AcceptAsync(u.P)).Should().Be(JointActionStatus.Ok);
        return u;
    }

    private async Task<Category> AddCategory(string userId, string name, CategoryKind kind, bool archived = false,
        string? color = null, string? icon = null, BudgetGroup group = BudgetGroup.Essentials, bool showWeekly = false)
    {
        await using var db = fx.NewContext();
        var c = new Category
        {
            UserId = userId, Name = name, Kind = kind, IsArchived = archived, ColorHex = color, Icon = icon,
            Group = group, ShowWeekly = showWeekly,
        };
        db.Categories.Add(c);
        await db.SaveChangesAsync();
        return c;
    }

    private async Task<RecurringTransaction> AddRecurring(string userId, int categoryId, long amount, bool active = true)
    {
        await using var db = fx.NewContext();
        var r = new RecurringTransaction
        {
            UserId = userId, CategoryId = categoryId, AmountMinor = amount, Frequency = RecurrenceFrequency.Monthly,
            StartDate = new DateOnly(2026, 11, 1), NextDueDate = new DateOnly(2026, 12, 1), IsActive = active,
        };
        db.RecurringTransactions.Add(r);
        await db.SaveChangesAsync();
        return r;
    }

    private async Task<Transaction> AddTx(string userId, int categoryId, long amount, DateOnly date,
        TransactionType type = TransactionType.Standard, string? createdBy = null)
    {
        await using var db = fx.NewContext();
        var t = new Transaction
        {
            UserId = userId, CategoryId = categoryId, AmountMinor = amount, Date = date, Type = type,
            CreatedByUserId = createdBy,
        };
        db.Transactions.Add(t);
        await db.SaveChangesAsync();
        return t;
    }

    private async Task<T> Q<T>(Func<MyBudget.Data.AppDbContext, Task<T>> q)
    {
        await using var db = fx.NewContext();
        return await q(db);
    }

    private Task<List<BudgetNotification>> Notes(string recipient) =>
        Q(db => db.BudgetNotifications.Where(n => n.RecipientUserId == recipient).ToListAsync());

    // ── Propose ───────────────────────────────────────────────────────────────

    [Fact]
    public async Task Propose_requires_confirmed_partner_either_direction()
    {
        // Only P→L exists, and L proposes to P: the partnership counts in either direction.
        var u = await SeedUsers("jbs1", lToP: null, pToL: true);
        (await Sut().ProposeAsync(u.L, u.P, useMyBudget: true)).Should().Be(JointActionStatus.Ok);

        var v = await SeedUsers("jbs1b");
        (await Sut().ProposeAsync(v.L, v.S, useMyBudget: true)).Should().Be(JointActionStatus.NotAPartner);
        (await Q(db => db.JointBudgets.AnyAsync(j => j.LedgerUserId == v.L))).Should().BeFalse();
    }

    [Fact]
    public async Task Propose_to_self_is_rejected()
    {
        var u = await SeedUsers("jbs2");
        (await Sut().ProposeAsync(u.L, u.L, useMyBudget: true)).Should().Be(JointActionStatus.CannotPartnerSelf);
    }

    [Fact]
    public async Task Crossing_proposals_second_gets_AlreadyLinked()
    {
        var u = await SeedUsers("jbs3");
        (await Sut().ProposeAsync(u.L, u.P, useMyBudget: true)).Should().Be(JointActionStatus.Ok);
        (await Sut().ProposeAsync(u.P, u.L, useMyBudget: true)).Should().Be(JointActionStatus.AlreadyLinked);
        (await Sut().ProposeAsync(u.P, u.T, useMyBudget: false)).Should().Be(JointActionStatus.AlreadyLinked);

        var row = await Q(db => db.JointBudgets.SingleAsync(j => j.LedgerUserId == u.L));
        row.PartnerUserId.Should().Be(u.P);
        row.ProposedByUserId.Should().Be(u.L);
        row.Status.Should().Be(JointBudgetStatus.Proposed);
        row.CreatedAt.Should().Be(Now);
        (await Notes(u.P)).Should().ContainSingle(n => n.Kind == BudgetNotificationKind.JointProposed
            && n.ActorUserId == u.L && n.LedgerUserId == u.L);
    }

    [Fact]
    public async Task UseMyBudget_false_makes_the_other_user_the_ledger()
    {
        var u = await SeedUsers("jbs4");
        (await Sut().ProposeAsync(u.P, u.L, useMyBudget: false)).Should().Be(JointActionStatus.Ok);
        var row = await Q(db => db.JointBudgets.SingleAsync(j => j.LedgerUserId == u.L));
        row.PartnerUserId.Should().Be(u.P);
        row.ProposedByUserId.Should().Be(u.P);
        (await Notes(u.L)).Should().ContainSingle(n => n.Kind == BudgetNotificationKind.JointProposed && n.LedgerUserId == u.L);
    }

    // ── Accept / decline / cancel ───────────────────────────────────────────────

    [Fact]
    public async Task Accept_activates_upserts_editor_share_and_notifies_proposer()
    {
        var u = await SeedUsers("jbs5");   // L→P Viewer
        (await Sut().ProposeAsync(u.L, u.P, useMyBudget: true)).Should().Be(JointActionStatus.Ok);
        (await Notes(u.P)).Should().ContainSingle(n => n.Kind == BudgetNotificationKind.JointProposed);

        (await Sut().AcceptAsync(u.P)).Should().Be(JointActionStatus.Ok);

        var row = await Q(db => db.JointBudgets.SingleAsync(j => j.LedgerUserId == u.L));
        row.Status.Should().Be(JointBudgetStatus.Active);
        row.AcceptedAt.Should().Be(Now);
        (await Q(db => db.BudgetShares.SingleAsync(s => s.OwnerUserId == u.L && s.MemberUserId == u.P)))
            .Role.Should().Be(BudgetRole.Editor);
        (await Notes(u.L)).Should().ContainSingle(n => n.Kind == BudgetNotificationKind.JointAccepted && n.ActorUserId == u.P);
        (await new JointBudgetResolver(fx).GetLedgerUserIdAsync(u.P)).Should().Be(u.L);

        // No share at all → one is inserted as Editor.
        var v = await SeedUsers("jbs5b", lToP: null, pToL: true);
        (await Sut().ProposeAsync(v.P, v.L, useMyBudget: false)).Should().Be(JointActionStatus.Ok);
        (await Sut().AcceptAsync(v.L)).Should().Be(JointActionStatus.Ok);
        var share = await Q(db => db.BudgetShares.SingleAsync(s => s.OwnerUserId == v.L && s.MemberUserId == v.P));
        share.Role.Should().Be(BudgetRole.Editor);
        share.GrantedAt.Should().Be(Now);
    }

    [Fact]
    public async Task Only_the_recipient_can_accept_or_decline_and_only_proposer_can_cancel()
    {
        var u = await SeedUsers("jbs6");
        (await Sut().ProposeAsync(u.L, u.P, useMyBudget: true)).Should().Be(JointActionStatus.Ok);

        (await Sut().AcceptAsync(u.L)).Should().Be(JointActionStatus.NotFound);
        (await Sut().DeclineAsync(u.L)).Should().Be(JointActionStatus.NotFound);
        (await Sut().CancelAsync(u.P)).Should().Be(JointActionStatus.NotFound);
        (await Sut().AcceptAsync(u.S)).Should().Be(JointActionStatus.NotFound);
        (await Sut().LeaveAsync(u.P)).Should().Be(JointActionStatus.NotFound);   // not Active yet

        (await Q(db => db.JointBudgets.SingleAsync(j => j.LedgerUserId == u.L))).Status.Should().Be(JointBudgetStatus.Proposed);

        (await Sut().AcceptAsync(u.P)).Should().Be(JointActionStatus.Ok);
        (await Sut().AcceptAsync(u.P)).Should().Be(JointActionStatus.NotFound);  // already Active
        (await Sut().CancelAsync(u.L)).Should().Be(JointActionStatus.NotFound);
    }

    [Fact]
    public async Task Decline_and_cancel_delete_the_row()
    {
        var u = await SeedUsers("jbs7");
        (await Sut().ProposeAsync(u.L, u.P, useMyBudget: true)).Should().Be(JointActionStatus.Ok);
        (await Sut().DeclineAsync(u.P)).Should().Be(JointActionStatus.Ok);
        (await Q(db => db.JointBudgets.AnyAsync(j => j.LedgerUserId == u.L))).Should().BeFalse();
        (await Notes(u.L)).Should().ContainSingle(n => n.Kind == BudgetNotificationKind.JointDeclined && n.ActorUserId == u.P);

        (await Sut().ProposeAsync(u.L, u.P, useMyBudget: true)).Should().Be(JointActionStatus.Ok);
        (await Notes(u.P)).Count(n => n.Kind == BudgetNotificationKind.JointProposed && n.ReadAt == null).Should().Be(2);
        (await Sut().CancelAsync(u.L)).Should().Be(JointActionStatus.Ok);
        (await Q(db => db.JointBudgets.AnyAsync(j => j.LedgerUserId == u.L))).Should().BeFalse();
        (await Notes(u.P)).Should().NotContain(n => n.Kind == BudgetNotificationKind.JointProposed && n.ReadAt == null);
        (await Notes(u.P)).Should().NotContain(n => n.Kind == BudgetNotificationKind.JointDeclined);
    }

    // ── Leave ───────────────────────────────────────────────────────────────

    [Fact]
    public async Task Leave_keeps_share_and_rows_and_notifies_other()
    {
        var u = await SeedActive("jbs8");
        var groceries = await AddCategory(u.L, "Groceries", CategoryKind.Expense);
        var logged = await AddTx(u.L, groceries.Id, 1200, new DateOnly(2026, 11, 10), createdBy: u.P);

        (await Sut().LeaveAsync(u.P)).Should().Be(JointActionStatus.Ok);

        (await new JointBudgetResolver(fx).GetLedgerUserIdAsync(u.P)).Should().Be(u.P);
        (await Q(db => db.JointBudgets.AnyAsync(j => j.LedgerUserId == u.L))).Should().BeFalse();
        (await Q(db => db.BudgetShares.AnyAsync(s => s.OwnerUserId == u.L && s.MemberUserId == u.P))).Should().BeTrue();
        (await Q(db => db.Transactions.SingleAsync(t => t.Id == logged.Id))).UserId.Should().Be(u.L);
        (await Notes(u.L)).Should().ContainSingle(n => n.Kind == BudgetNotificationKind.JointLeft && n.ActorUserId == u.P);

        // The ledger side can leave too.
        var v = await SeedActive("jbs8b");
        (await Sut().LeaveAsync(v.L)).Should().Be(JointActionStatus.Ok);
        (await Notes(v.P)).Should().ContainSingle(n => n.Kind == BudgetNotificationKind.JointLeft && n.ActorUserId == v.L);
    }

    /// <summary>A factory whose contexts delete the joint row (inside the same DB transaction) just before the first save,
    /// i.e. a concurrent leave that won the race.</summary>
    private sealed class RacingLeaveFactory(SqliteInMemoryFixture fx, int jointId)
        : Microsoft.EntityFrameworkCore.IDbContextFactory<MyBudget.Data.AppDbContext>
    {
        private readonly DeleteFirst _interceptor = new(jointId);

        public MyBudget.Data.AppDbContext CreateDbContext() =>
            fx.CreateDbContext(_interceptor);

        private sealed class DeleteFirst(int jointId) : Microsoft.EntityFrameworkCore.Diagnostics.SaveChangesInterceptor
        {
            private bool _done;

            public override async ValueTask<Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<int>> SavingChangesAsync(
                Microsoft.EntityFrameworkCore.Diagnostics.DbContextEventData eventData,
                Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<int> result, CancellationToken ct = default)
            {
                if (!_done)
                {
                    _done = true;
                    await eventData.Context!.Database.ExecuteSqlRawAsync("DELETE FROM JointBudgets WHERE Id = {0}", [jointId], ct);
                }
                return result;
            }
        }
    }

    [Fact]
    public async Task Concurrent_double_leave_returns_NotFound_not_an_exception()
    {
        var u = await SeedActive("jbs33");
        var id = await Q(db => db.JointBudgets.Where(j => j.LedgerUserId == u.L).Select(j => j.Id).SingleAsync());
        var sut = new JointBudgetService(new RacingLeaveFactory(fx, id), new FixedTimeProvider(Now),
            NullLogger<JointBudgetService>.Instance);

        (await sut.LeaveAsync(u.P)).Should().Be(JointActionStatus.NotFound);
    }

    [Fact]
    public async Task Accept_is_rejected_when_either_user_is_already_on_another_joint_row()
    {
        var u = await SeedUsers("jbs34");
        (await Sut().ProposeAsync(u.L, u.P, useMyBudget: true)).Should().Be(JointActionStatus.Ok);
        // A row that slipped past ProposeAsync's check (e.g. a concurrent proposal): P is the LEDGER on another row.
        await using (var db = fx.NewContext())
        {
            db.JointBudgets.Add(new JointBudget
            {
                LedgerUserId = u.P, PartnerUserId = u.T, ProposedByUserId = u.P, Status = JointBudgetStatus.Proposed, CreatedAt = Now,
            });
            await db.SaveChangesAsync();
        }

        (await Sut().AcceptAsync(u.P)).Should().Be(JointActionStatus.AlreadyLinked);
        (await Q(db => db.JointBudgets.SingleAsync(j => j.LedgerUserId == u.L))).Status.Should().Be(JointBudgetStatus.Proposed);
    }

    // ── Import recurring ─────────────────────────────────────────────────────────

    [Fact]
    public async Task Import_moves_active_items_maps_categories_and_returns_count()
    {
        var u = await SeedActive("jbs9");
        var ledgerSalary = await AddCategory(u.L, "salary", CategoryKind.Income);
        var pSalary = await AddCategory(u.P, "Salary", CategoryKind.Income);
        var pPhone = await AddCategory(u.P, "Phone", CategoryKind.Expense, color: "#123456", icon: "phone",
            group: BudgetGroup.Lifestyle, showWeekly: true);
        var r1 = await AddRecurring(u.P, pSalary.Id, 300000);
        var r2 = await AddRecurring(u.P, pPhone.Id, 5000);
        var inactive = await AddRecurring(u.P, pPhone.Id, 900, active: false);

        (await Sut().ImportRecurringAsync(u.P)).Should().Be(2);

        var joint = await Q(db => db.JointBudgets.SingleAsync(j => j.LedgerUserId == u.L));
        var moved1 = await Q(db => db.RecurringTransactions.SingleAsync(r => r.Id == r1.Id));
        moved1.UserId.Should().Be(u.L);
        moved1.CreatedByUserId.Should().Be(u.P);
        moved1.CategoryId.Should().Be(ledgerSalary.Id);
        moved1.ImportedViaJointBudgetId.Should().Be(joint.Id);
        moved1.ImportedFromCategoryId.Should().Be(pSalary.Id);

        var moved2 = await Q(db => db.RecurringTransactions.SingleAsync(r => r.Id == r2.Id));
        moved2.UserId.Should().Be(u.L);
        var phoneCopy = await Q(db => db.Categories.SingleAsync(c => c.Id == moved2.CategoryId));
        phoneCopy.UserId.Should().Be(u.L);
        phoneCopy.Name.Should().Be("Phone");
        phoneCopy.Kind.Should().Be(CategoryKind.Expense);
        phoneCopy.ColorHex.Should().Be("#123456");
        phoneCopy.Icon.Should().Be("phone");
        phoneCopy.Group.Should().Be(BudgetGroup.Lifestyle);
        phoneCopy.ShowWeekly.Should().BeTrue();

        (await Q(db => db.RecurringTransactions.SingleAsync(r => r.Id == inactive.Id))).UserId.Should().Be(u.P);
        (await Sut().ImportRecurringAsync(u.P)).Should().Be(0);
    }

    [Fact]
    public async Task Import_restores_archived_match_and_suffixes_kind_clash()
    {
        var u = await SeedActive("jbs10");
        var gym = await AddCategory(u.L, "Gym", CategoryKind.Expense, archived: true);
        await AddCategory(u.L, "Bonus", CategoryKind.Expense, archived: true);
        var pGym = await AddCategory(u.P, "gym", CategoryKind.Expense);
        var pBonus = await AddCategory(u.P, "Bonus", CategoryKind.Income);
        var rGym = await AddRecurring(u.P, pGym.Id, 4000);
        var rBonus = await AddRecurring(u.P, pBonus.Id, 10000);

        (await Sut().ImportRecurringAsync(u.P)).Should().Be(2);

        (await Q(db => db.RecurringTransactions.SingleAsync(r => r.Id == rGym.Id))).CategoryId.Should().Be(gym.Id);
        (await Q(db => db.Categories.SingleAsync(c => c.Id == gym.Id))).IsArchived.Should().BeFalse();

        var bonusCat = await Q(async db =>
        {
            var id = (await db.RecurringTransactions.SingleAsync(r => r.Id == rBonus.Id)).CategoryId;
            return await db.Categories.SingleAsync(c => c.Id == id);
        });
        bonusCat.UserId.Should().Be(u.L);
        bonusCat.Name.Should().Be("Bonus (Income)");
        bonusCat.Kind.Should().Be(CategoryKind.Income);
    }

    [Fact]
    public async Task Import_by_ledger_user_or_non_joint_returns_null()
    {
        var u = await SeedActive("jbs11");
        (await Sut().ImportRecurringAsync(u.L)).Should().BeNull();
        (await Sut().ImportRecurringAsync(u.S)).Should().BeNull();
        (await Sut().ImportTransactionsAsync(u.L, new DateOnly(2026, 11, 1))).Should().BeNull();
        (await Sut().ImportTransactionsAsync(u.S, new DateOnly(2026, 11, 1))).Should().BeNull();

        var v = await SeedUsers("jbs11b");
        (await Sut().ProposeAsync(v.L, v.P, useMyBudget: true)).Should().Be(JointActionStatus.Ok);
        (await Sut().ImportRecurringAsync(v.P)).Should().BeNull();   // still Proposed
    }

    // ── Import transactions (backfill) ───────────────────────────────────────────────

    [Fact]
    public async Task ImportTransactions_moves_standard_rows_since_date_only()
    {
        var u = await SeedActive("jbs12");
        var lFood = await AddCategory(u.L, "Food", CategoryKind.Expense);
        var pFood = await AddCategory(u.P, "food", CategoryKind.Expense);
        var oct28 = await AddTx(u.P, pFood.Id, 100, new DateOnly(2026, 10, 28));
        var nov3 = await AddTx(u.P, pFood.Id, 200, new DateOnly(2026, 11, 3));
        var nov10 = await AddTx(u.P, pFood.Id, 300, new DateOnly(2026, 11, 10));
        var transfer = await AddTx(u.P, pFood.Id, 400, new DateOnly(2026, 11, 5), TransactionType.Transfer);

        (await Sut().ImportTransactionsAsync(u.P, new DateOnly(2026, 11, 1))).Should().Be(2);

        var joint = await Q(db => db.JointBudgets.SingleAsync(j => j.LedgerUserId == u.L));
        foreach (var id in new[] { nov3.Id, nov10.Id })
        {
            var t = await Q(db => db.Transactions.SingleAsync(x => x.Id == id));
            t.UserId.Should().Be(u.L);
            t.CreatedByUserId.Should().Be(u.P);
            t.CategoryId.Should().Be(lFood.Id);
            t.ImportedViaJointBudgetId.Should().Be(joint.Id);
            t.ImportedFromCategoryId.Should().Be(pFood.Id);
        }
        foreach (var id in new[] { oct28.Id, transfer.Id })
            (await Q(db => db.Transactions.SingleAsync(x => x.Id == id))).UserId.Should().Be(u.P);

        (await Sut().ImportTransactionsAsync(u.P, new DateOnly(2026, 11, 1))).Should().Be(0);
    }

    [Fact]
    public async Task ImportTransactions_skips_reconciliation_rows()
    {
        var u = await SeedActive("jbs21");
        var lRecon = await AddCategory(u.L, TransactionService.ReconciliationDebitCategoryName, CategoryKind.Expense, archived: true);
        var pRecon = await AddCategory(u.P, TransactionService.ReconciliationDebitCategoryName, CategoryKind.Expense, archived: true);
        var pFood = await AddCategory(u.P, "Food", CategoryKind.Expense);
        var trueUp = await AddTx(u.P, pRecon.Id, 4200, new DateOnly(2026, 11, 4));
        await using (var db = fx.NewContext())
        {
            (await db.Transactions.SingleAsync(t => t.Id == trueUp.Id)).Description = TransactionService.ReconciliationDescription;
            await db.SaveChangesAsync();
        }
        var food = await AddTx(u.P, pFood.Id, 100, new DateOnly(2026, 11, 5));

        (await Sut().GetStateAsync(u.P))!.PersonalTransactionCountThisMonth.Should().Be(1);
        (await Sut().ImportTransactionsAsync(u.P, new DateOnly(2026, 11, 1))).Should().Be(1);

        (await Q(db => db.Transactions.SingleAsync(t => t.Id == trueUp.Id))).UserId.Should().Be(u.P);
        (await Q(db => db.Transactions.SingleAsync(t => t.Id == food.Id))).UserId.Should().Be(u.L);
        (await Q(db => db.Categories.SingleAsync(c => c.Id == lRecon.Id))).IsArchived.Should().BeTrue();
        (await Q(db => db.Categories.CountAsync(c => c.UserId == u.L
            && c.Name == TransactionService.ReconciliationDebitCategoryName))).Should().Be(1);
    }

    [Fact]
    public async Task Import_of_row_in_archived_category_keeps_ledger_category_archived()
    {
        var u = await SeedActive("jbs22");
        var lOld = await AddCategory(u.L, "Old", CategoryKind.Expense, archived: true);
        var pOld = await AddCategory(u.P, "Old", CategoryKind.Expense, archived: true);
        var pLegacy = await AddCategory(u.P, "Legacy", CategoryKind.Expense, archived: true);
        var t1 = await AddTx(u.P, pOld.Id, 100, new DateOnly(2026, 11, 3));
        var t2 = await AddTx(u.P, pLegacy.Id, 200, new DateOnly(2026, 11, 3));

        (await Sut().ImportTransactionsAsync(u.P, new DateOnly(2026, 11, 1))).Should().Be(2);

        (await Q(db => db.Transactions.SingleAsync(t => t.Id == t1.Id))).CategoryId.Should().Be(lOld.Id);
        (await Q(db => db.Categories.SingleAsync(c => c.Id == lOld.Id))).IsArchived.Should().BeTrue();
        var legacyCopy = await Q(async db =>
        {
            var id = (await db.Transactions.SingleAsync(t => t.Id == t2.Id)).CategoryId;
            return await db.Categories.SingleAsync(c => c.Id == id);
        });
        legacyCopy.UserId.Should().Be(u.L);
        legacyCopy.Name.Should().Be("Legacy");
        legacyCopy.IsArchived.Should().BeTrue();
    }

    [Fact]
    public async Task ImportTransactions_shows_in_joint_month_report()
    {
        var u = await SeedActive("jbs13");
        var lFood = await AddCategory(u.L, "Food", CategoryKind.Expense);
        var pFood = await AddCategory(u.P, "Food", CategoryKind.Expense);
        await AddTx(u.L, lFood.Id, 1000, new DateOnly(2026, 11, 2));
        await AddTx(u.P, pFood.Id, 2500, new DateOnly(2026, 11, 4));

        (await Sut().ImportTransactionsAsync(u.P, new DateOnly(2026, 11, 1))).Should().Be(1);

        var report = await Budgeting().GetMonthlyReportAsync(u.L, 2026, 11);
        report.Single(r => r.CategoryId == lFood.Id).SpentMinor.Should().Be(3500);
    }

    /// <summary>Partner pot plus one IncomeAllocation leg (no ledger stamp, i.e. allocated from personal checking).</summary>
    private async Task<(int Pot, SavingsContribution Leg)> AddAllocationLeg(string userId, long amount, DateOnly date,
        int? sourceTransactionId = null, SavingsContributionSource source = SavingsContributionSource.IncomeAllocation)
    {
        await using var db = fx.NewContext();
        var pot = new SavingsAccount { UserId = userId, Name = "Rainy " + Guid.NewGuid().ToString("N")[..6], CreatedAt = Now,
            CurrentBalanceMinor = amount };
        db.SavingsAccounts.Add(pot);
        await db.SaveChangesAsync();
        var leg = new SavingsContribution
        {
            UserId = userId, SavingsAccountId = pot.Id, AmountMinor = amount, Date = date, Source = source,
            SourceTransactionId = sourceTransactionId, CreatedAt = Now,
        };
        db.SavingsContributions.Add(leg);
        await db.SaveChangesAsync();
        return (pot.Id, leg);
    }

    [Fact]
    public async Task ImportTransactions_moves_allocation_legs_so_joint_checking_is_exact()
    {
        var u = await SeedActive("jbs30");
        await AddCategory(u.L, "Salary", CategoryKind.Income);
        var pSalary = await AddCategory(u.P, "Salary", CategoryKind.Income);
        var income = await AddTx(u.P, pSalary.Id, 300_000, new DateOnly(2026, 11, 2));
        var (_, leg) = await AddAllocationLeg(u.P, 100_000, new DateOnly(2026, 11, 2), income.Id);
        var (_, oldLeg) = await AddAllocationLeg(u.P, 5_000, new DateOnly(2026, 10, 20));
        var (_, spendLeg) = await AddAllocationLeg(u.P, -2_000, new DateOnly(2026, 11, 4), source: SavingsContributionSource.Spend);
        var budgeting = Budgeting();
        var ledgerBefore = await budgeting.GetCheckingBalanceMinorAsync(u.L);
        var partnerBefore = await budgeting.GetCheckingBalanceMinorAsync(u.P);

        (await Sut().ImportTransactionsAsync(u.P, new DateOnly(2026, 11, 1))).Should().Be(1);

        (await budgeting.GetCheckingBalanceMinorAsync(u.L)).Should().Be(ledgerBefore + 200_000);
        // The moved income (+3000) and the moved leg (-1000) both leave the personal pool: net -2000, nothing else.
        (await budgeting.GetCheckingBalanceMinorAsync(u.P)).Should().Be(partnerBefore - 200_000);
        var joint = await Q(db => db.JointBudgets.SingleAsync(j => j.LedgerUserId == u.L));
        var moved = await Q(db => db.SavingsContributions.SingleAsync(c => c.Id == leg.Id));
        moved.UserId.Should().Be(u.P);
        moved.LedgerUserId.Should().Be(u.L);
        moved.ImportedViaJointBudgetId.Should().Be(joint.Id);
        foreach (var id in new[] { oldLeg.Id, spendLeg.Id })
        {
            var stay = await Q(db => db.SavingsContributions.SingleAsync(c => c.Id == id));
            stay.LedgerUserId.Should().BeNull();
            stay.ImportedViaJointBudgetId.Should().BeNull();
        }
    }

    [Fact]
    public async Task Checking_totals_unchanged_by_import_then_leave()
    {
        var u = await SeedActive("jbs31");
        var pSalary = await AddCategory(u.P, "Salary", CategoryKind.Income);
        var income = await AddTx(u.P, pSalary.Id, 300_000, new DateOnly(2026, 11, 2));
        var (_, leg) = await AddAllocationLeg(u.P, 100_000, new DateOnly(2026, 11, 2), income.Id);
        var budgeting = Budgeting();
        var ledgerBefore = await budgeting.GetCheckingBalanceMinorAsync(u.L);
        var partnerBefore = await budgeting.GetCheckingBalanceMinorAsync(u.P);
        await Sut().ImportTransactionsAsync(u.P, new DateOnly(2026, 11, 1));

        (await Sut().LeaveAsync(u.L)).Should().Be(JointActionStatus.Ok);

        var back = await Q(db => db.SavingsContributions.SingleAsync(c => c.Id == leg.Id));
        back.LedgerUserId.Should().BeNull();
        back.ImportedViaJointBudgetId.Should().BeNull();
        (await budgeting.GetCheckingBalanceMinorAsync(u.L)).Should().Be(ledgerBefore);
        (await budgeting.GetCheckingBalanceMinorAsync(u.P)).Should().Be(partnerBefore);
    }

    // ── Unwind on leave / revoke ───────────────────────────────────────────────────

    [Fact]
    public async Task Leave_sends_back_recurring_items_partner_created_while_joint()
    {
        var u = await SeedActive("jbs32");
        var lFood = await AddCategory(u.L, "Food", CategoryKind.Expense, color: "#123456");
        var pFood = await AddCategory(u.P, "food", CategoryKind.Expense);
        var lRent = await AddCategory(u.L, "Rent", CategoryKind.Expense);
        // Created by the partner in the joint ledger (untagged), one by the ledger user, and a partner-logged row.
        RecurringTransaction partnerMade, ledgerMade;
        await using (var db = fx.NewContext())
        {
            partnerMade = new RecurringTransaction
            {
                UserId = u.L, CategoryId = lFood.Id, AmountMinor = 1234, Frequency = RecurrenceFrequency.Monthly,
                StartDate = new DateOnly(2026, 11, 1), NextDueDate = new DateOnly(2026, 12, 1), IsActive = true, CreatedByUserId = u.P,
            };
            var partnerRent = new RecurringTransaction
            {
                UserId = u.L, CategoryId = lRent.Id, AmountMinor = 9000, Frequency = RecurrenceFrequency.Monthly,
                StartDate = new DateOnly(2026, 11, 1), NextDueDate = new DateOnly(2026, 12, 1), IsActive = true, CreatedByUserId = u.P,
            };
            ledgerMade = new RecurringTransaction
            {
                UserId = u.L, CategoryId = lFood.Id, AmountMinor = 555, Frequency = RecurrenceFrequency.Monthly,
                StartDate = new DateOnly(2026, 11, 1), NextDueDate = new DateOnly(2026, 12, 1), IsActive = true,
            };
            db.RecurringTransactions.AddRange(partnerMade, partnerRent, ledgerMade);
            await db.SaveChangesAsync();
        }
        var loggedWhileJoint = await AddTx(u.L, lFood.Id, 999, new DateOnly(2026, 11, 12), createdBy: u.P);

        (await Sut().LeaveAsync(u.P)).Should().Be(JointActionStatus.Ok);

        var back = await Q(db => db.RecurringTransactions.SingleAsync(r => r.Id == partnerMade.Id));
        back.UserId.Should().Be(u.P);
        back.CategoryId.Should().Be(pFood.Id);   // mapped by name (case-insensitive) into the partner ledger
        back.CreatedByUserId.Should().BeNull();
        back.ImportedViaJointBudgetId.Should().BeNull();
        back.ImportedFromCategoryId.Should().BeNull();
        var rentBack = await Q(db => db.RecurringTransactions.Include(r => r.Category).SingleAsync(r => r.AmountMinor == 9000 && r.UserId == u.P));
        rentBack.Category.UserId.Should().Be(u.P);
        rentBack.Category.Name.Should().Be("Rent");

        var stays = await Q(db => db.RecurringTransactions.SingleAsync(r => r.Id == ledgerMade.Id));
        stays.UserId.Should().Be(u.L);
        stays.CategoryId.Should().Be(lFood.Id);
        (await Q(db => db.Transactions.SingleAsync(t => t.Id == loggedWhileJoint.Id))).UserId.Should().Be(u.L);
    }

    [Fact]
    public async Task Leave_returns_imported_rows_to_original_categories()
    {
        var u = await SeedActive("jbs14");
        var lFood = await AddCategory(u.L, "Food", CategoryKind.Expense);
        var pFood = await AddCategory(u.P, "Food", CategoryKind.Expense);
        var tx = await AddTx(u.P, pFood.Id, 700, new DateOnly(2026, 11, 3));
        var rec = await AddRecurring(u.P, pFood.Id, 5000);
        (await Sut().ImportTransactionsAsync(u.P, new DateOnly(2026, 11, 1))).Should().Be(1);
        (await Sut().ImportRecurringAsync(u.P)).Should().Be(1);

        // While joint: the partner edits the imported amount and logs a new (untagged) row.
        await using (var db = fx.NewContext())
        {
            (await db.Transactions.SingleAsync(t => t.Id == tx.Id)).AmountMinor = 750;
            await db.SaveChangesAsync();
        }
        var untagged = await AddTx(u.L, lFood.Id, 999, new DateOnly(2026, 11, 12), createdBy: u.P);

        (await Sut().LeaveAsync(u.P)).Should().Be(JointActionStatus.Ok);

        var back = await Q(db => db.Transactions.SingleAsync(t => t.Id == tx.Id));
        back.UserId.Should().Be(u.P);
        back.CategoryId.Should().Be(pFood.Id);
        back.CreatedByUserId.Should().BeNull();
        back.ImportedViaJointBudgetId.Should().BeNull();
        back.ImportedFromCategoryId.Should().BeNull();
        back.AmountMinor.Should().Be(750);

        var recBack = await Q(db => db.RecurringTransactions.SingleAsync(r => r.Id == rec.Id));
        recBack.UserId.Should().Be(u.P);
        recBack.CategoryId.Should().Be(pFood.Id);
        recBack.CreatedByUserId.Should().BeNull();
        recBack.ImportedViaJointBudgetId.Should().BeNull();
        recBack.ImportedFromCategoryId.Should().BeNull();

        var stay = await Q(db => db.Transactions.SingleAsync(t => t.Id == untagged.Id));
        stay.UserId.Should().Be(u.L);
        stay.CreatedByUserId.Should().Be(u.P);
    }

    [Fact]
    public async Task Leave_falls_back_to_name_mapping_when_original_category_is_gone()
    {
        var u = await SeedActive("jbs15");
        var lFood = await AddCategory(u.L, "Food", CategoryKind.Expense, color: "#abcdef");
        var pFood = await AddCategory(u.P, "Food", CategoryKind.Expense);
        var tx = await AddTx(u.P, pFood.Id, 700, new DateOnly(2026, 11, 3));
        (await Sut().ImportTransactionsAsync(u.P, new DateOnly(2026, 11, 1))).Should().Be(1);

        // The partner's original category is gone (FK sets the tag null).
        await using (var db = fx.NewContext())
        {
            db.Categories.Remove(await db.Categories.SingleAsync(c => c.Id == pFood.Id));
            await db.SaveChangesAsync();
        }
        (await Q(db => db.Transactions.SingleAsync(t => t.Id == tx.Id))).ImportedFromCategoryId.Should().BeNull();

        (await Sut().LeaveAsync(u.P)).Should().Be(JointActionStatus.Ok);

        var back = await Q(db => db.Transactions.SingleAsync(t => t.Id == tx.Id));
        back.UserId.Should().Be(u.P);
        var cat = await Q(db => db.Categories.SingleAsync(c => c.Id == back.CategoryId));
        cat.UserId.Should().Be(u.P);
        cat.Name.Should().Be("Food");
        cat.ColorHex.Should().Be("#abcdef");
        back.ImportedViaJointBudgetId.Should().BeNull();
        _ = lFood;
    }

    [Fact]
    public async Task Budget_revoke_on_active_joint_unwinds()
    {
        var u = await SeedActive("jbs16");
        await AddCategory(u.L, "Food", CategoryKind.Expense);
        var pFood = await AddCategory(u.P, "Food", CategoryKind.Expense);
        var tx = await AddTx(u.P, pFood.Id, 700, new DateOnly(2026, 11, 3));
        var rec = await AddRecurring(u.P, pFood.Id, 5000);
        await Sut().ImportTransactionsAsync(u.P, new DateOnly(2026, 11, 1));
        await Sut().ImportRecurringAsync(u.P);

        (await Sharing().RevokeBudgetMemberAsync(u.L, u.P)).Should().BeTrue();

        var back = await Q(db => db.Transactions.SingleAsync(t => t.Id == tx.Id));
        back.UserId.Should().Be(u.P);
        back.CategoryId.Should().Be(pFood.Id);
        back.ImportedViaJointBudgetId.Should().BeNull();
        (await Q(db => db.RecurringTransactions.SingleAsync(r => r.Id == rec.Id))).UserId.Should().Be(u.P);
        (await Q(db => db.JointBudgets.AnyAsync(j => j.Status == JointBudgetStatus.Active
            && (j.LedgerUserId == u.L || j.PartnerUserId == u.L)))).Should().BeFalse();
    }

    [Fact]
    public async Task Former_partner_gets_no_notifications_or_access_after_budget_revoke()
    {
        var u = await SeedActive("jbs16b");
        var groceries = await AddCategory(u.L, "Groceries", CategoryKind.Expense);
        (await Sharing().RevokeBudgetMemberAsync(u.L, u.P)).Should().BeTrue();
        var before = (await Notes(u.P)).Count;

        // The ledger keeps editing its plan; the former partner is no longer a recipient.
        (await Budgeting().UpsertBudgetForOwnerAsync(u.L, u.L, groceries.Id, 2026, 12, 400m)).Should().BeTrue();
        (await Budgeting().UpsertBudgetForOwnerAsync(u.P, u.L, groceries.Id, 2026, 12, 900m)).Should().BeFalse();

        (await Notes(u.P)).Should().HaveCount(before);
        (await Q(db => JointLedger.FindActiveAsync(db, u.P, default))).Should().BeNull();
        (await Q(db => JointLedger.ResolveLedgerAsync(db, u.P, default))).Should().Be(u.P);
        (await Q(db => LedgerAccessCheck.GetAsync(db, u.P, u.L, default))).Should().Be(LedgerAccess.None);
    }

    [Fact]
    public async Task Budget_revoke_ends_joint_and_notifies_partner()
    {
        var u = await SeedActive("jbs17");
        (await Sharing().RevokeBudgetMemberAsync(u.L, u.P)).Should().BeTrue();
        (await Q(db => db.JointBudgets.AnyAsync(j => j.LedgerUserId == u.L))).Should().BeFalse();
        (await Q(db => db.BudgetShares.AnyAsync(s => s.OwnerUserId == u.L && s.MemberUserId == u.P))).Should().BeFalse();
        (await Notes(u.P)).Should().ContainSingle(n => n.Kind == BudgetNotificationKind.JointLeft && n.ActorUserId == u.L);

        // A Proposed joint is removed too, without a JointLeft.
        var v = await SeedUsers("jbs17b");
        (await Sut().ProposeAsync(v.L, v.P, useMyBudget: true)).Should().Be(JointActionStatus.Ok);
        (await Sharing().RevokeBudgetMemberAsync(v.L, v.P)).Should().BeTrue();
        (await Q(db => db.JointBudgets.AnyAsync(j => j.LedgerUserId == v.L))).Should().BeFalse();
        (await Notes(v.P)).Should().NotContain(n => n.Kind == BudgetNotificationKind.JointLeft);
    }

    [Fact]
    public async Task Demoting_joint_partner_to_viewer_is_rejected()
    {
        var u = await SeedActive("jbs18");
        (await Sharing().UpdateBudgetShareRoleAsync(u.L, u.P, BudgetRole.Viewer)).Should().BeFalse();
        (await Q(db => db.BudgetShares.SingleAsync(s => s.OwnerUserId == u.L && s.MemberUserId == u.P)))
            .Role.Should().Be(BudgetRole.Editor);
        (await Sharing().UpdateBudgetShareRoleAsync(u.L, u.P, BudgetRole.Editor)).Should().BeTrue();

        // Not joint: demotion still works.
        var v = await SeedUsers("jbs18b", lToP: BudgetRole.Editor);
        (await Sharing().UpdateBudgetShareRoleAsync(v.L, v.P, BudgetRole.Viewer)).Should().BeTrue();
    }

    // ── State / candidates ─────────────────────────────────────────────────────

    [Fact]
    public async Task GetState_reports_both_sides_and_personal_counts()
    {
        var u = await SeedUsers("jbs19");
        (await Sut().GetStateAsync(u.L)).Should().BeNull();
        (await Sut().ProposeAsync(u.P, u.L, useMyBudget: false)).Should().Be(JointActionStatus.Ok);

        var asL = (await Sut().GetStateAsync(u.L))!;
        asL.Status.Should().Be(JointBudgetStatus.Proposed);
        asL.LedgerIsMine.Should().BeTrue();
        asL.ProposedByMe.Should().BeFalse();
        asL.PartnerUserId.Should().Be(u.P);
        asL.PartnerName.Should().Be("Sam");

        var pCat = await AddCategory(u.P, "Phone", CategoryKind.Expense);
        await AddRecurring(u.P, pCat.Id, 100);
        await AddRecurring(u.P, pCat.Id, 100, active: false);
        await AddTx(u.P, pCat.Id, 100, new DateOnly(2026, 11, 2));
        await AddTx(u.P, pCat.Id, 100, new DateOnly(2026, 10, 30));
        (await Sut().GetStateAsync(u.P))!.PersonalRecurringCount.Should().Be(0);   // not Active yet

        (await Sut().AcceptAsync(u.L)).Should().Be(JointActionStatus.Ok);
        var asP = (await Sut().GetStateAsync(u.P))!;
        asP.Status.Should().Be(JointBudgetStatus.Active);
        asP.LedgerIsMine.Should().BeFalse();
        asP.ProposedByMe.Should().BeTrue();
        asP.PartnerName.Should().Be("Alex");
        asP.PersonalRecurringCount.Should().Be(1);
        asP.PersonalTransactionCountThisMonth.Should().Be(1);
        (await Sut().GetStateAsync(u.L))!.PersonalRecurringCount.Should().Be(0);
    }

    [Fact]
    public async Task Candidates_list_partners_both_directions_without_emails()
    {
        var u = await SeedUsers("jbs20");   // L→P, P→T
        var forP = await Sut().GetCandidatesAsync(u.P);
        forP.Select(c => c.UserId).Should().BeEquivalentTo([u.L, u.T]);
        forP.Single(c => c.UserId == u.L).Name.Should().Be("Alex");
        forP.Single(c => c.UserId == u.T).Name.Should().Be("Partner");
        forP.Should().NotContain(c => c.Name.Contains('@'));

        (await Sut().GetCandidatesAsync(u.L)).Select(c => c.UserId).Should().BeEquivalentTo([u.P]);
        (await Sut().GetCandidatesAsync(u.S)).Should().BeEmpty();

        (await Sut().ProposeAsync(u.L, u.P, useMyBudget: true)).Should().Be(JointActionStatus.Ok);
        (await Sut().GetCandidatesAsync(u.P)).Should().BeEmpty();
        (await Sut().GetCandidatesAsync(u.L)).Should().BeEmpty();
    }

    [Fact]
    public async Task Candidates_exclude_users_already_in_a_joint()
    {
        var u = await SeedUsers("jbs23");   // L→P, P→T
        var x = $"jbs23-X";
        await using (var db = fx.NewContext())
        {
            db.Users.Add(TestData.User(x));
            db.BudgetShares.Add(new BudgetShare { OwnerUserId = u.T, MemberUserId = x, Role = BudgetRole.Viewer, GrantedAt = Now });
            await db.SaveChangesAsync();
        }
        (await Sut().ProposeAsync(u.T, x, useMyBudget: true)).Should().Be(JointActionStatus.Ok);   // T is now in a joint row

        (await Sut().GetCandidatesAsync(u.P)).Select(c => c.UserId).Should().BeEquivalentTo([u.L]);
    }

    // ── Account deletion ─────────────────────────────────────────────────────

    [Fact]
    public async Task Deleting_ledger_user_sends_imported_rows_back_first()
    {
        var u = await SeedActive("jbs24");
        await AddCategory(u.L, "Food", CategoryKind.Expense);
        var pFood = await AddCategory(u.P, "Food", CategoryKind.Expense);
        var tx = await AddTx(u.P, pFood.Id, 700, new DateOnly(2026, 11, 3));
        var rec = await AddRecurring(u.P, pFood.Id, 5000);
        await Sut().ImportTransactionsAsync(u.P, new DateOnly(2026, 11, 1));
        await Sut().ImportRecurringAsync(u.P);

        await Sut().EndForAccountDeletionAsync(u.L);

        (await Q(db => db.JointBudgets.AnyAsync(j => j.LedgerUserId == u.L || j.PartnerUserId == u.L))).Should().BeFalse();
        var back = await Q(db => db.Transactions.SingleAsync(t => t.Id == tx.Id));
        back.UserId.Should().Be(u.P);
        back.CategoryId.Should().Be(pFood.Id);
        back.ImportedViaJointBudgetId.Should().BeNull();
        (await Q(db => db.RecurringTransactions.SingleAsync(r => r.Id == rec.Id))).UserId.Should().Be(u.P);

        // Nothing the partner imported is left under the ledger user, so the account's cascade delete can't take it.
        (await Q(db => db.Transactions.AnyAsync(t => t.UserId == u.L && (t.ImportedViaJointBudgetId != null || t.ImportedFromCategoryId != null))))
            .Should().BeFalse();
        (await Q(db => db.RecurringTransactions.AnyAsync(r => r.UserId == u.L))).Should().BeFalse();

        // The survivor is told, on a row keyed to their own ledger so the deleted user's cascade can't remove it.
        (await Notes(u.P)).Should().ContainSingle(n => n.Kind == BudgetNotificationKind.JointLeft)
            .Which.LedgerUserId.Should().Be(u.P);

        await Sut().EndForAccountDeletionAsync("jbs24-nobody");   // no joint: no-op
    }
}
