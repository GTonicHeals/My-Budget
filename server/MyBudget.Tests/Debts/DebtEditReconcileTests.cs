using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MyBudget.Features.Debts.Domain;
using MyBudget.Features.Debts.Dtos;
using MyBudget.Features.Debts.Services;
using MyBudget.Tests.Infrastructure;

namespace MyBudget.Tests.Debts;

/// <summary>Editing manual debt payments in place and the "Reconcile" true-up. Own fixture, so counts stay isolated.</summary>
public class DebtEditReconcileTests(SqliteInMemoryFixture fx) : IClassFixture<SqliteInMemoryFixture>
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

    [Fact]
    public async Task Edit_payment_changes_amount_rebalances_and_repoints_the_mirror()
    {
        const string user = "dbe-edit";
        await SeedUserAsync(user);
        var svc = NewService();
        var debt = await svc.CreateDebtAsync(user, new DebtInput("Loan", 1_000m));
        await svc.RecordPaymentAsync(user, debt.Id, 100m, Today, note: "typo");

        int paymentId;
        await using (var ctx = fx.NewContext())
            paymentId = (await ctx.DebtPayments.SingleAsync(p => p.DebtId == debt.Id)).Id;

        (await svc.UpdatePaymentAsync(user, paymentId, 150m, Today, note: "fixed")).Should().BeTrue();

        await using var verify = fx.NewContext();
        (await verify.Debts.SingleAsync(d => d.Id == debt.Id)).CurrentBalanceMinor.Should().Be(85_000);
        var p = await verify.DebtPayments.SingleAsync(x => x.Id == paymentId);
        p.AmountMinor.Should().Be(15_000);
        p.Note.Should().Be("fixed");
        var cat = await verify.Categories.SingleAsync(c => c.UserId == user && c.Name == DebtService.PaymentCategoryName);
        (await verify.Transactions.SingleAsync(t => t.UserId == user && t.CategoryId == cat.Id)).AmountMinor.Should().Be(15_000);
    }

    [Fact]
    public async Task Edit_payment_is_capped_at_available_balance()
    {
        const string user = "dbe-cap";
        await SeedUserAsync(user);
        var svc = NewService();
        var debt = await svc.CreateDebtAsync(user, new DebtInput("Loan", 200m));
        await svc.RecordPaymentAsync(user, debt.Id, 50m, Today);

        int paymentId;
        await using (var ctx = fx.NewContext())
            paymentId = (await ctx.DebtPayments.SingleAsync(p => p.DebtId == debt.Id)).Id;

        (await svc.UpdatePaymentAsync(user, paymentId, 999m, Today)).Should().BeTrue();

        await using var verify = fx.NewContext();
        (await verify.Debts.SingleAsync(d => d.Id == debt.Id)).CurrentBalanceMinor.Should().Be(0);
        (await verify.DebtPayments.SingleAsync(x => x.Id == paymentId)).AmountMinor.Should().Be(20_000);
    }

    [Fact]
    public async Task Edit_payment_rejects_non_manual_rows()
    {
        const string user = "dbe-guard";
        await SeedUserAsync(user);
        var svc = NewService();
        var debt = await svc.CreateDebtAsync(user, new DebtInput("Loan", 1_000m));
        (await svc.ReconcileAsync(user, debt.Id, 800m, Today)).Should().BeTrue();

        int reconId;
        await using (var ctx = fx.NewContext())
            reconId = (await ctx.DebtPayments.SingleAsync(p => p.DebtId == debt.Id && p.Source == DebtPaymentSource.Reconciliation)).Id;

        (await svc.UpdatePaymentAsync(user, reconId, 123m, Today)).Should().BeFalse();
    }

    [Fact]
    public async Task Edit_payment_of_another_users_debt_is_rejected_and_changes_nothing()
    {
        await SeedUserAsync("dbe-own");
        await SeedUserAsync("dbe-intruder");
        var svc = NewService();
        var debt = await svc.CreateDebtAsync("dbe-own", new DebtInput("Loan", 1_000m));
        await svc.RecordPaymentAsync("dbe-own", debt.Id, 100m, Today);
        int paymentId;
        await using (var ctx = fx.NewContext())
            paymentId = (await ctx.DebtPayments.SingleAsync(p => p.DebtId == debt.Id)).Id;

        (await svc.UpdatePaymentAsync("dbe-intruder", paymentId, 5m, Today)).Should().BeFalse();

        await using var verify = fx.NewContext();
        (await verify.DebtPayments.SingleAsync(x => x.Id == paymentId)).AmountMinor.Should().Be(10_000);
        (await verify.Debts.SingleAsync(d => d.Id == debt.Id)).CurrentBalanceMinor.Should().Be(90_000);
    }

    [Fact]
    public async Task Reconcile_sets_balance_and_logs_a_signed_row_without_a_mirror()
    {
        const string user = "dbe-recon";
        await SeedUserAsync(user);
        var svc = NewService();
        var debt = await svc.CreateDebtAsync(user, new DebtInput("Loan", 1_000m));

        (await svc.ReconcileAsync(user, debt.Id, 800m, Today)).Should().BeTrue();

        await using (var verify = fx.NewContext())
        {
            (await verify.Debts.SingleAsync(d => d.Id == debt.Id)).CurrentBalanceMinor.Should().Be(80_000);
            var row = await verify.DebtPayments.SingleAsync(p => p.DebtId == debt.Id && p.Source == DebtPaymentSource.Reconciliation);
            row.AmountMinor.Should().Be(20_000, "positive means the reconcile reduced the balance");
            (await verify.Transactions.CountAsync(t => t.UserId == user)).Should().Be(0);
        }

        (await svc.ReconcileAsync(user, debt.Id, 900m, Today)).Should().BeTrue();
        await using var v2 = fx.NewContext();
        (await v2.Debts.SingleAsync(d => d.Id == debt.Id)).CurrentBalanceMinor.Should().Be(90_000);
        (await v2.DebtPayments.CountAsync(p => p.DebtId == debt.Id && p.Source == DebtPaymentSource.Reconciliation && p.AmountMinor < 0))
            .Should().Be(1);
    }

    [Fact]
    public async Task Reconcile_to_the_same_balance_is_a_no_op_and_a_negative_figure_clamps_to_zero()
    {
        const string user = "dbe-recon-edge";
        await SeedUserAsync(user);
        var svc = NewService();
        var debt = await svc.CreateDebtAsync(user, new DebtInput("Loan", 100m));

        (await svc.ReconcileAsync(user, debt.Id, 100m, Today)).Should().BeTrue();
        await using (var ctx = fx.NewContext())
            (await ctx.DebtPayments.CountAsync(p => p.DebtId == debt.Id)).Should().Be(0);

        (await svc.ReconcileAsync(user, debt.Id, -50m, Today)).Should().BeTrue();
        await using var verify = fx.NewContext();
        (await verify.Debts.SingleAsync(d => d.Id == debt.Id)).CurrentBalanceMinor.Should().Be(0);
    }

    [Fact]
    public async Task Reconcile_of_another_users_debt_is_rejected()
    {
        await SeedUserAsync("dbe-recon-own");
        await SeedUserAsync("dbe-recon-intruder");
        var svc = NewService();
        var debt = await svc.CreateDebtAsync("dbe-recon-own", new DebtInput("Loan", 1_000m));

        (await svc.ReconcileAsync("dbe-recon-intruder", debt.Id, 500m, Today)).Should().BeFalse();

        await using var verify = fx.NewContext();
        (await verify.Debts.SingleAsync(d => d.Id == debt.Id)).CurrentBalanceMinor.Should().Be(100_000);
    }
}
