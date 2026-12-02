using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MyBudget.Features.Budgeting.Domain;
using MyBudget.Features.Debts.Domain;
using MyBudget.Features.Debts.Dtos;
using MyBudget.Features.Debts.Services;
using MyBudget.Features.Sharing.Domain;
using MyBudget.Tests.Infrastructure;

namespace MyBudget.Tests.Debts;

public class DebtServiceTests(SqliteInMemoryFixture fx) : IClassFixture<SqliteInMemoryFixture>
{
    private static readonly DateTimeOffset Now = new(2026, 3, 1, 12, 0, 0, TimeSpan.Zero);
    private static DateOnly Today => DateOnly.FromDateTime(Now.UtcDateTime);
    private DebtService NewService() => new(fx, new FixedTimeProvider(Now));

    private async Task SeedUserAsync(string userId)
    {
        await using var ctx = fx.NewContext();
        if (!await ctx.Users.AnyAsync(u => u.Id == userId))
            ctx.Users.Add(TestData.User(userId));
        await ctx.SaveChangesAsync();
    }

    private async Task AddDebtAllocationAsync(
        string user, int debtId, long allocMinor, RecurrenceFrequency freq, bool active = true)
    {
        await using var ctx = fx.NewContext();
        var cat = new Category { UserId = user, Name = "Salary", Kind = CategoryKind.Income };
        ctx.Categories.Add(cat);
        await ctx.SaveChangesAsync();
        ctx.RecurringTransactions.Add(new RecurringTransaction
        {
            UserId = user, CategoryId = cat.Id, AmountMinor = 500_000, Currency = "CAD",
            Frequency = freq, StartDate = Today, NextDueDate = Today, IsActive = active,
            DebtId = debtId, DebtAllocationAmountMinor = allocMinor, CreatedAt = Now,
        });
        await ctx.SaveChangesAsync();
    }

    // The balance invariant: balance is original minus the payment rows, floored at 0. Reconciliation rows
    // are signed and so are subtracted like any other.
    private async Task AssertBalanceIsOriginalMinusPaymentsAsync(int debtId)
    {
        await using var ctx = fx.NewContext();
        var debt = await ctx.Debts.SingleAsync(d => d.Id == debtId);
        var paid = await ctx.DebtPayments.Where(p => p.DebtId == debtId).SumAsync(p => (long?)p.AmountMinor) ?? 0;
        debt.CurrentBalanceMinor.Should().Be(Math.Max(0, debt.OriginalPrincipalMinor - paid));
    }

    [Fact]
    public async Task Estimated_payoff_date_is_forecast_from_active_recurring_allocations()
    {
        const string user = "dbt-forecast";
        await SeedUserAsync(user);
        var svc = NewService();
        var debt = await svc.CreateDebtAsync(user, new DebtInput("Loan", 1_000m));
        await AddDebtAllocationAsync(user, debt.Id, allocMinor: 10_000, RecurrenceFrequency.Monthly);

        var s = (await svc.GetDebtsAsync(user)).Single(d => d.Debt.Id == debt.Id);
        s.EstimatedPayoffDate.Should().Be(Today.AddMonths(10));
    }

    [Fact]
    public async Task Inactive_or_missing_allocations_leave_the_payoff_unknown()
    {
        const string user = "dbt-noforecast";
        await SeedUserAsync(user);
        var svc = NewService();
        var debt = await svc.CreateDebtAsync(user, new DebtInput("Loan", 1_000m));

        (await svc.GetDebtsAsync(user)).Single(d => d.Debt.Id == debt.Id)
            .EstimatedPayoffDate.Should().BeNull("no schedules target the debt yet");

        await AddDebtAllocationAsync(user, debt.Id, allocMinor: 10_000, RecurrenceFrequency.Monthly, active: false);
        (await svc.GetDebtsAsync(user)).Single(d => d.Debt.Id == debt.Id)
            .EstimatedPayoffDate.Should().BeNull("inactive schedules don't count toward the forecast");
    }

    [Fact]
    public async Task Create_defaults_balance_to_principal_and_reports_zero_progress()
    {
        const string user = "dbt-create";
        await SeedUserAsync(user);
        var svc = NewService();

        var debt = await svc.CreateDebtAsync(user, new DebtInput("Car loan", OriginalPrincipal: 10_000m));

        var s = (await svc.GetDebtsAsync(user)).Single(d => d.Debt.Id == debt.Id);
        s.BalanceMinor.Should().Be(1_000_000);
        s.OriginalMinor.Should().Be(1_000_000);
        s.Progress.Should().Be(0);
        s.IsOwned.Should().BeTrue();
    }

    [Fact]
    public async Task Payment_reduces_balance_logs_ledger_and_mirrors_transfer()
    {
        const string user = "dbt-pay";
        await SeedUserAsync(user);
        var svc = NewService();
        var debt = await svc.CreateDebtAsync(user, new DebtInput("Loan", 1_000m));

        (await svc.RecordPaymentAsync(user, debt.Id, 250m, Today, note: "extra")).Should().BeTrue();

        await using var ctx = fx.NewContext();
        (await ctx.Debts.SingleAsync(d => d.Id == debt.Id)).CurrentBalanceMinor.Should().Be(75_000);
        var payment = await ctx.DebtPayments.SingleAsync(p => p.DebtId == debt.Id);
        payment.AmountMinor.Should().Be(25_000);
        payment.Source.Should().Be(DebtPaymentSource.Manual);

        var cat = await ctx.Categories.SingleAsync(c => c.UserId == user && c.Name == DebtService.PaymentCategoryName);
        var ledger = await ctx.Transactions.SingleAsync(t => t.UserId == user && t.CategoryId == cat.Id);
        ledger.Type.Should().Be(TransactionType.Transfer);
        ledger.AmountMinor.Should().Be(25_000);
        await AssertBalanceIsOriginalMinusPaymentsAsync(debt.Id);
    }

    [Fact]
    public async Task Payment_is_capped_at_remaining_balance()
    {
        const string user = "dbt-overpay";
        await SeedUserAsync(user);
        var svc = NewService();
        var debt = await svc.CreateDebtAsync(user, new DebtInput("Small", 100m));

        await svc.RecordPaymentAsync(user, debt.Id, 999m, Today);

        await using var ctx = fx.NewContext();
        (await ctx.Debts.SingleAsync(d => d.Id == debt.Id)).CurrentBalanceMinor.Should().Be(0);
        (await ctx.DebtPayments.SingleAsync(p => p.DebtId == debt.Id)).AmountMinor.Should().Be(10_000);
        await AssertBalanceIsOriginalMinusPaymentsAsync(debt.Id);
    }

    [Fact]
    public async Task Paying_a_cleared_debt_or_a_non_positive_amount_is_refused_and_changes_nothing()
    {
        const string user = "dbt-refuse";
        await SeedUserAsync(user);
        var svc = NewService();
        var debt = await svc.CreateDebtAsync(user, new DebtInput("Small", 100m));
        await svc.RecordPaymentAsync(user, debt.Id, 100m, Today);

        (await svc.RecordPaymentAsync(user, debt.Id, 10m, Today)).Should().BeFalse("already paid off");
        var open = await svc.CreateDebtAsync(user, new DebtInput("Open", 100m));
        (await svc.RecordPaymentAsync(user, open.Id, 0m, Today)).Should().BeFalse();
        (await svc.RecordPaymentAsync(user, open.Id, -5m, Today)).Should().BeFalse();

        await using var ctx = fx.NewContext();
        (await ctx.DebtPayments.CountAsync(p => p.UserId == user)).Should().Be(1);
        (await ctx.Transactions.CountAsync(t => t.UserId == user)).Should().Be(1);
    }

    [Fact]
    public async Task Intruder_cannot_see_or_pay_another_users_debt()
    {
        const string owner = "dbt-owner";
        const string intruder = "dbt-intruder";
        await SeedUserAsync(owner);
        await SeedUserAsync(intruder);
        var svc = NewService();
        var debt = await svc.CreateDebtAsync(owner, new DebtInput("Private", 500m));

        (await svc.GetDebtsAsync(intruder)).Should().NotContain(d => d.Debt.Id == debt.Id);
        (await svc.GetPaymentsAsync(intruder, debt.Id)).Should().BeEmpty();
        (await svc.RecordPaymentAsync(intruder, debt.Id, 50m, Today)).Should().BeFalse();
        (await svc.UpdateDebtAsync(intruder, debt.Id, new DebtInput("Hacked", 1m))).Should().BeFalse();
        (await svc.ArchiveDebtAsync(intruder, debt.Id)).Should().BeFalse();
    }

    [Fact]
    public async Task Archived_debts_move_to_the_archived_list_and_back()
    {
        const string user = "dbt-archive";
        await SeedUserAsync(user);
        var svc = NewService();
        var debt = await svc.CreateDebtAsync(user, new DebtInput("Loan", 100m));

        (await svc.ArchiveDebtAsync(user, debt.Id)).Should().BeTrue();
        (await svc.GetDebtsAsync(user)).Should().BeEmpty();
        (await svc.GetArchivedDebtsAsync(user)).Should().ContainSingle();

        (await svc.RestoreDebtAsync(user, debt.Id)).Should().BeTrue();
        (await svc.GetDebtsAsync(user)).Should().ContainSingle();
    }

    // ----- Shared debts (family members) -----

    private async Task<(string Owner, string Member, int DebtId)> SeedSharedDebtAsync(DebtRole? role)
    {
        var id = Guid.NewGuid().ToString("N")[..8];
        var (owner, member) = ($"dbt-so-{id}", $"dbt-sm-{id}");
        await SeedUserAsync(owner);
        await SeedUserAsync(member);
        var debt = await NewService().CreateDebtAsync(owner, new DebtInput("Mortgage", 1_000m));
        if (role is { } r)
        {
            await using var ctx = fx.NewContext();
            ctx.DebtMembers.Add(new MyBudget.Features.Sharing.Domain.DebtMember { DebtId = debt.Id, UserId = member, Role = r, GrantedAt = Now });
            await ctx.SaveChangesAsync();
        }
        return (owner, member, debt.Id);
    }

    [Fact]
    public async Task Shared_debt_is_visible_to_a_member_flagged_not_owned_with_its_history()
    {
        var (owner, member, debtId) = await SeedSharedDebtAsync(DebtRole.Viewer);
        var svc = NewService();
        await svc.RecordPaymentAsync(owner, debtId, 100m, Today);

        var seen = (await svc.GetDebtsAsync(member)).Should().ContainSingle(d => d.Debt.Id == debtId).Subject;
        seen.IsOwned.Should().BeFalse();
        (await svc.HasAccessAsync(member, debtId)).Should().BeTrue();
        (await svc.GetPaymentsAsync(member, debtId)).Should().ContainSingle();
        (await svc.GetDebtsAsync(owner)).Single(d => d.Debt.Id == debtId).IsOwned.Should().BeTrue();
    }

    [Fact]
    public async Task An_editor_pays_a_shared_debt_and_the_mirror_row_goes_in_their_own_ledger()
    {
        var (owner, member, debtId) = await SeedSharedDebtAsync(DebtRole.Editor);
        var svc = NewService();

        (await svc.RecordPaymentAsync(member, debtId, 250m, Today)).Should().BeTrue();

        await using var ctx = fx.NewContext();
        (await ctx.Debts.SingleAsync(d => d.Id == debtId)).CurrentBalanceMinor.Should().Be(75_000);
        (await ctx.DebtPayments.SingleAsync(p => p.DebtId == debtId)).UserId.Should().Be(member);
        (await ctx.Transactions.CountAsync(t => t.UserId == member && t.Type == TransactionType.Transfer)).Should().Be(1);
        (await ctx.Transactions.AnyAsync(t => t.UserId == owner)).Should().BeFalse();
        await AssertBalanceIsOriginalMinusPaymentsAsync(debtId);
    }

    [Fact]
    public async Task An_editor_may_correct_any_manual_payment_but_not_reconcile_rename_or_archive()
    {
        var (owner, member, debtId) = await SeedSharedDebtAsync(DebtRole.Editor);
        var svc = NewService();
        await svc.RecordPaymentAsync(owner, debtId, 100m, Today);
        int ownersPayment;
        await using (var ctx = fx.NewContext())
            ownersPayment = (await ctx.DebtPayments.SingleAsync(p => p.DebtId == debtId)).Id;

        (await svc.UpdatePaymentAsync(member, ownersPayment, 150m, Today)).Should().BeTrue();

        await using var verify = fx.NewContext();
        (await verify.Debts.SingleAsync(d => d.Id == debtId)).CurrentBalanceMinor.Should().Be(85_000);
        (await svc.ReconcileAsync(member, debtId, 1m, Today)).Should().BeFalse();
        (await svc.UpdateDebtAsync(member, debtId, new DebtInput("Hacked", 1m))).Should().BeFalse();
        (await svc.ArchiveDebtAsync(member, debtId)).Should().BeFalse();
        await using var after = fx.NewContext();
        (await after.Debts.SingleAsync(d => d.Id == debtId)).Name.Should().Be("Mortgage");
        await AssertBalanceIsOriginalMinusPaymentsAsync(debtId);
    }

    [Fact]
    public async Task A_viewer_can_read_but_cannot_pay_or_edit_and_nothing_changes()
    {
        var (owner, member, debtId) = await SeedSharedDebtAsync(DebtRole.Viewer);
        var svc = NewService();
        await svc.RecordPaymentAsync(owner, debtId, 100m, Today);
        int paymentId;
        await using (var ctx = fx.NewContext())
            paymentId = (await ctx.DebtPayments.SingleAsync(p => p.DebtId == debtId)).Id;

        (await svc.RecordPaymentAsync(member, debtId, 50m, Today)).Should().BeFalse();
        (await svc.UpdatePaymentAsync(member, paymentId, 5m, Today)).Should().BeFalse();

        await using var verify = fx.NewContext();
        (await verify.Debts.SingleAsync(d => d.Id == debtId)).CurrentBalanceMinor.Should().Be(90_000);
        (await verify.DebtPayments.CountAsync(p => p.DebtId == debtId)).Should().Be(1);
        (await verify.Transactions.AnyAsync(t => t.UserId == member)).Should().BeFalse();
    }

    [Fact]
    public async Task A_stranger_sees_and_changes_nothing_on_a_debt_nobody_shared_with_them()
    {
        var (owner, _, debtId) = await SeedSharedDebtAsync(role: null);
        var stranger = "dbt-stranger-" + Guid.NewGuid().ToString("N")[..6];
        await SeedUserAsync(stranger);
        var svc = NewService();
        await svc.RecordPaymentAsync(owner, debtId, 100m, Today);
        int paymentId;
        await using (var ctx = fx.NewContext())
            paymentId = (await ctx.DebtPayments.SingleAsync(p => p.DebtId == debtId)).Id;

        (await svc.HasAccessAsync(stranger, debtId)).Should().BeFalse();
        (await svc.IsArchivedAsync(stranger, debtId)).Should().BeFalse();
        (await svc.RecordPaymentAsync(stranger, debtId, 50m, Today)).Should().BeFalse();
        (await svc.UpdatePaymentAsync(stranger, paymentId, 5m, Today)).Should().BeFalse();

        await using var verify = fx.NewContext();
        (await verify.Debts.SingleAsync(d => d.Id == debtId)).CurrentBalanceMinor.Should().Be(90_000);
    }

    [Fact]
    public async Task Revoking_a_member_takes_effect_on_the_next_call()
    {
        var (_, member, debtId) = await SeedSharedDebtAsync(DebtRole.Editor);
        var svc = NewService();
        (await svc.RecordPaymentAsync(member, debtId, 10m, Today)).Should().BeTrue();

        await using (var ctx = fx.NewContext())
        {
            ctx.DebtMembers.RemoveRange(ctx.DebtMembers.Where(m => m.DebtId == debtId));
            await ctx.SaveChangesAsync();
        }

        (await svc.HasAccessAsync(member, debtId)).Should().BeFalse();
        (await svc.GetDebtsAsync(member)).Should().BeEmpty();
        (await svc.GetPaymentsAsync(member, debtId)).Should().BeEmpty();
        (await svc.RecordPaymentAsync(member, debtId, 10m, Today)).Should().BeFalse();
    }

    [Fact]
    public async Task A_shared_debt_forecast_counts_every_family_members_recurring_allocation()
    {
        var (owner, member, debtId) = await SeedSharedDebtAsync(DebtRole.Editor);
        await AddDebtAllocationAsync(member, debtId, 10_000, RecurrenceFrequency.Monthly);

        (await NewService().GetDebtsAsync(owner)).Single(d => d.Debt.Id == debtId)
            .EstimatedPayoffDate.Should().NotBeNull();
    }
}
