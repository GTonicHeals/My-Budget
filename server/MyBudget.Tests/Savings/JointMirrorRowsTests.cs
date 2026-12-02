using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MyBudget.Features.Budgeting.Domain;
using MyBudget.Features.Budgeting.Services;
using MyBudget.Features.Debts.Domain;
using MyBudget.Features.Debts.Services;
using MyBudget.Features.Savings.Domain;
using MyBudget.Features.Savings.Services;
using MyBudget.Features.Sharing.Domain;
using MyBudget.Tests.Infrastructure;

namespace MyBudget.Tests.Savings;

/// <summary>
/// In a joint budget the partner's savings and debt cash movements land in the budget owner's ledger (stamped
/// with the partner as the creator), and a goal-to-Checking allocation draws the joint Checking balance.
/// </summary>
public class JointMirrorRowsTests(SqliteInMemoryFixture fx) : IClassFixture<SqliteInMemoryFixture>
{
    private static readonly DateTimeOffset Now = new(2026, 3, 15, 12, 0, 0, TimeSpan.Zero);
    private static DateOnly Today => DateOnly.FromDateTime(Now.UtcDateTime);

    private TransferService Transfers() => new(fx, new FixedTimeProvider(Now), new BudgetingService(fx, new FixedTimeProvider(Now)));
    private SavingsService Savings() => new(fx, new FixedTimeProvider(Now));
    private DebtService Debts() => new(fx, new FixedTimeProvider(Now));

    private sealed record Seed(string L, string P, int PotId, int DebtId);

    private async Task<Seed> SeedAsync(string prefix, bool joint = true, long ledgerIncomeMinor = 100_000, long potMinor = 50_000)
    {
        var l = prefix + "-L"; var p = prefix + "-P";
        await using var db = fx.NewContext();
        db.Users.AddRange(TestData.User(l), TestData.User(p));
        if (joint)
        {
            db.BudgetShares.Add(new BudgetShare { OwnerUserId = l, MemberUserId = p, Role = BudgetRole.Editor, GrantedAt = Now });
            db.JointBudgets.Add(new JointBudget
            {
                LedgerUserId = l, PartnerUserId = p, ProposedByUserId = l,
                Status = JointBudgetStatus.Active, CreatedAt = Now, AcceptedAt = Now,
            });
        }
        var salary = new Category { UserId = l, Name = "Salary", Kind = CategoryKind.Income };
        var pot = new SavingsAccount { UserId = p, Name = "Ppot", CurrentBalanceMinor = potMinor };
        var debt = new Debt { UserId = p, Name = "Visa", OriginalPrincipalMinor = 100_000, CurrentBalanceMinor = 100_000 };
        db.Categories.Add(salary);
        db.SavingsAccounts.Add(pot);
        db.Debts.Add(debt);
        await db.SaveChangesAsync();
        db.Transactions.Add(new Transaction { UserId = l, CategoryId = salary.Id, AmountMinor = ledgerIncomeMinor, Date = Today });
        await db.SaveChangesAsync();
        return new Seed(l, p, pot.Id, debt.Id);
    }

    [Fact]
    public async Task Partner_debt_payment_mirror_lands_in_ledger_with_actor()
    {
        var s = await SeedAsync("jm-debt");
        (await Debts().RecordPaymentAsync(s.P, s.DebtId, 50m, Today)).Should().BeTrue();

        await using var db = fx.NewContext();
        var tx = await db.Transactions.SingleAsync(t => t.Type == TransactionType.Transfer && t.UserId == s.L);
        tx.CreatedByUserId.Should().Be(s.P);
        (await db.DebtPayments.SingleAsync(d => d.DebtId == s.DebtId)).UserId.Should().Be(s.P);
        (await db.Categories.AnyAsync(c => c.UserId == s.L && c.Name == "Debt Payment")).Should().BeTrue();
        (await db.Transactions.AnyAsync(t => t.UserId == s.P)).Should().BeFalse();
    }

    [Fact]
    public async Task Partner_allocation_draws_joint_checking_not_personal()
    {
        var s = await SeedAsync("jm-alloc");
        await Transfers().AllocateFromCheckingAsync(s.P, s.PotId, 200m, Today);

        (await new BudgetingService(fx, new FixedTimeProvider(Now)).GetCheckingBalanceMinorAsync(s.L)).Should().Be(80_000);
        await using var db = fx.NewContext();
        var c = await db.SavingsContributions.SingleAsync(x => x.SavingsAccountId == s.PotId);
        c.UserId.Should().Be(s.P);
        c.LedgerUserId.Should().Be(s.L);
        var tx = await db.Transactions.SingleAsync(t => t.Type == TransactionType.Transfer && (t.UserId == s.L || t.UserId == s.P));
        tx.UserId.Should().Be(s.L);
        tx.CreatedByUserId.Should().Be(s.P);
    }

    [Fact]
    public async Task Partner_checking_balance_is_the_joint_ledgers()
    {
        var s = await SeedAsync("jm-bal");
        (await Transfers().GetCheckingBalanceMinorAsync(s.P)).Should().Be(100_000);
        (await Transfers().GetCheckingBalanceMinorAsync(s.L)).Should().Be(100_000);
    }

    [Fact]
    public async Task Partner_allocation_over_joint_checking_is_rejected()
    {
        var s = await SeedAsync("jm-over");
        var act = () => Transfers().AllocateFromCheckingAsync(s.P, s.PotId, 1001m, Today);
        (await act.Should().ThrowAsync<TransferException>()).WithMessage("Insufficient checking balance*");
    }

    [Fact]
    public async Task Partner_savings_adjust_mirror_lands_in_ledger_and_edit_repoints_it()
    {
        var s = await SeedAsync("jm-adj");
        (await Savings().AdjustAsync(s.P, s.PotId, 40m, Today, isWithdrawal: false)).Should().BeTrue();

        int contributionId;
        await using (var db = fx.NewContext())
        {
            var tx = await db.Transactions.SingleAsync(t => t.Type == TransactionType.Transfer && (t.UserId == s.L || t.UserId == s.P));
            tx.UserId.Should().Be(s.L);
            tx.CreatedByUserId.Should().Be(s.P);
            contributionId = (await db.SavingsContributions.SingleAsync(c => c.Source == SavingsContributionSource.Manual && c.SavingsAccountId == s.PotId)).Id;
        }

        (await Savings().UpdateContributionAsync(s.P, contributionId, 25m, Today, isWithdrawal: false)).Should().BeTrue();
        await using var db2 = fx.NewContext();
        (await db2.Transactions.SingleAsync(t => t.Type == TransactionType.Transfer && (t.UserId == s.L || t.UserId == s.P))).AmountMinor.Should().Be(2_500);
    }

    [Fact]
    public async Task Solo_user_flows_unchanged()
    {
        var s = await SeedAsync("jm-solo", joint: false);
        await Debts().RecordPaymentAsync(s.P, s.DebtId, 10m, Today);
        await Savings().AdjustAsync(s.P, s.PotId, 5m, Today, false);

        await using var db = fx.NewContext();
        var rows = await db.Transactions.Where(t => t.Type == TransactionType.Transfer && (t.UserId == s.L || t.UserId == s.P)).ToListAsync();
        rows.Should().HaveCount(2).And.OnlyContain(t => t.UserId == s.P && t.CreatedByUserId == null);
        (await db.SavingsContributions.AllAsync(c => c.UserId != s.P || c.LedgerUserId == null)).Should().BeTrue();
    }

    [Fact]
    public async Task Checking_counts_a_partner_allocation_by_ledger_user_not_by_who_made_it()
    {
        var s = await SeedAsync("jm-count");
        await Transfers().AllocateFromCheckingAsync(s.P, s.PotId, 100m, Today);
        var budgeting = new BudgetingService(fx, new FixedTimeProvider(Now));

        (await budgeting.GetNetTransfersToSavingsMinorAsync(s.L)).Should().Be(10_000);
        (await budgeting.GetNetTransfersToSavingsMinorAsync(s.P)).Should().Be(0);
    }

    private async Task<int> SeedPotAsync(string owner, string name, bool archived)
    {
        await using var db = fx.NewContext();
        var pot = new SavingsAccount { UserId = owner, Name = name, CurrentBalanceMinor = 10_000, IsArchived = archived };
        db.SavingsAccounts.Add(pot);
        await db.SaveChangesAsync();
        return pot.Id;
    }

    [Fact]
    public async Task Ledger_user_deleting_goal_keeps_partner_mirror_rows()
    {
        var s = await SeedAsync("jm-delL");
        // Same name as the partner's goal, so the mirror description suffix ": Ppot" matches either.
        var ledgerPot = await SeedPotAsync(s.L, "Ppot", archived: true);
        (await Savings().AdjustAsync(s.P, s.PotId, 40m, Today, isWithdrawal: false)).Should().BeTrue();

        (await Savings().DeleteAccountAsync(s.L, ledgerPot)).Should().BeTrue();

        await using var db = fx.NewContext();
        (await db.Transactions.CountAsync(t => t.Type == TransactionType.Transfer && t.UserId == s.L && t.CreatedByUserId == s.P))
            .Should().Be(1);
    }

    [Fact]
    public async Task Partner_deleting_own_goal_removes_their_mirror_rows_in_ledger()
    {
        var s = await SeedAsync("jm-delP");
        (await Savings().AdjustAsync(s.P, s.PotId, 40m, Today, isWithdrawal: false)).Should().BeTrue();
        await using (var db = fx.NewContext())
        {
            (await db.SavingsAccounts.SingleAsync(a => a.Id == s.PotId)).IsArchived = true;
            await db.SaveChangesAsync();
        }

        (await Savings().DeleteAccountAsync(s.P, s.PotId)).Should().BeTrue();

        await using var db2 = fx.NewContext();
        (await db2.Transactions.AnyAsync(t => t.Type == TransactionType.Transfer && (t.UserId == s.L || t.UserId == s.P)))
            .Should().BeFalse();
    }

    [Fact]
    public async Task Partner_deleting_a_goal_funded_from_joint_checking_returns_only_its_balance_to_joint_checking()
    {
        var s = await SeedAsync("jm-delchk", potMinor: 0);
        await Transfers().AllocateFromCheckingAsync(s.P, s.PotId, 200m, Today);
        await Savings().WithdrawAsync(s.P, s.PotId, 50m, Today);
        await Transfers().AllocateFromCheckingAsync(s.P, s.PotId, 100m, Today);
        // Goal holds 250; joint Checking is 1000 - 300 = 700.
        await using (var db = fx.NewContext())
        {
            (await db.SavingsAccounts.SingleAsync(a => a.Id == s.PotId)).IsArchived = true;
            await db.SaveChangesAsync();
        }
        var budgeting = new BudgetingService(fx, new FixedTimeProvider(Now));
        (await budgeting.GetCheckingBalanceMinorAsync(s.L)).Should().Be(70_000);

        (await Savings().DeleteAccountAsync(s.P, s.PotId)).Should().BeTrue();

        (await budgeting.GetCheckingBalanceMinorAsync(s.L)).Should().Be(95_000, "only the goal's 250 balance returns to joint Checking");
        (await budgeting.GetCheckingBalanceMinorAsync(s.P)).Should().Be(0, "the partner's personal Checking is untouched");
    }

    [Fact]
    public async Task Ledger_user_editing_own_contribution_leaves_partner_identical_mirror_alone()
    {
        var s = await SeedAsync("jm-editL");
        var ledgerPot = await SeedPotAsync(s.L, "Ppot", archived: false);
        (await Savings().AdjustAsync(s.P, s.PotId, 40m, Today, isWithdrawal: false)).Should().BeTrue();
        (await Savings().AdjustAsync(s.L, ledgerPot, 40m, Today, isWithdrawal: false)).Should().BeTrue();
        int mine;
        await using (var db = fx.NewContext())
            mine = (await db.SavingsContributions.SingleAsync(c => c.SavingsAccountId == ledgerPot && c.Source == SavingsContributionSource.Manual)).Id;

        (await Savings().UpdateContributionAsync(s.L, mine, 25m, Today, isWithdrawal: false)).Should().BeTrue();

        await using var db2 = fx.NewContext();
        (await db2.Transactions.SingleAsync(t => t.Type == TransactionType.Transfer && t.CreatedByUserId == s.P)).AmountMinor.Should().Be(4_000);
        (await db2.Transactions.SingleAsync(t => t.Type == TransactionType.Transfer && t.UserId == s.L && t.CreatedByUserId == null))
            .AmountMinor.Should().Be(2_500);
    }

    [Fact]
    public async Task Ledger_user_editing_own_debt_payment_leaves_partner_identical_mirror_alone()
    {
        var s = await SeedAsync("jm-debtL");
        int ledgerDebt;
        await using (var db = fx.NewContext())
        {
            var d = new Debt { UserId = s.L, Name = "Visa", OriginalPrincipalMinor = 100_000, CurrentBalanceMinor = 100_000 };
            db.Debts.Add(d);
            await db.SaveChangesAsync();
            ledgerDebt = d.Id;
        }
        (await Debts().RecordPaymentAsync(s.P, s.DebtId, 50m, Today)).Should().BeTrue();
        (await Debts().RecordPaymentAsync(s.L, ledgerDebt, 50m, Today)).Should().BeTrue();
        int mine;
        await using (var db = fx.NewContext())
            mine = (await db.DebtPayments.SingleAsync(p => p.DebtId == ledgerDebt)).Id;

        (await Debts().UpdatePaymentAsync(s.L, mine, 20m, Today)).Should().BeTrue();

        await using var db2 = fx.NewContext();
        (await db2.Transactions.SingleAsync(t => t.Type == TransactionType.Transfer && t.CreatedByUserId == s.P)).AmountMinor.Should().Be(5_000);
        (await db2.Transactions.SingleAsync(t => t.Type == TransactionType.Transfer && t.UserId == s.L && t.CreatedByUserId == null))
            .AmountMinor.Should().Be(2_000);
    }
}
