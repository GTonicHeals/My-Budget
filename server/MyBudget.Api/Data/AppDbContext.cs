using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using MyBudget.Features.Budgeting.Domain;
using MyBudget.Features.Debts.Domain;
using MyBudget.Features.Savings.Domain;

namespace MyBudget.Data;

public class AppDbContext(DbContextOptions<AppDbContext> options) : IdentityDbContext<AppUser>(options)
{
    public DbSet<Category> Categories => Set<Category>();
    public DbSet<Budget> Budgets => Set<Budget>();
    public DbSet<Transaction> Transactions => Set<Transaction>();
    public DbSet<CarryOverPlan> CarryOverPlans => Set<CarryOverPlan>();
    public DbSet<CarryOverPlanMonth> CarryOverPlanMonths => Set<CarryOverPlanMonth>();
    public DbSet<BudgetMonthLock> BudgetMonthLocks => Set<BudgetMonthLock>();
    public DbSet<RecurringTransaction> RecurringTransactions => Set<RecurringTransaction>();
    public DbSet<SavingsAccount> SavingsAccounts => Set<SavingsAccount>();
    public DbSet<SavingsContribution> SavingsContributions => Set<SavingsContribution>();
    public DbSet<Debt> Debts => Set<Debt>();
    public DbSet<DebtPayment> DebtPayments => Set<DebtPayment>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        builder.Entity<AppUser>().Property(u => u.Theme).HasConversion<string>().HasMaxLength(32);

        builder.Entity<Category>(e =>
        {
            e.HasIndex(x => new { x.UserId, x.Name });
            e.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<Budget>(e =>
        {
            e.HasIndex(x => new { x.UserId, x.CategoryId, x.Year, x.Month }).IsUnique();
            e.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Category).WithMany().HasForeignKey(x => x.CategoryId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<Transaction>(e =>
        {
            e.HasIndex(x => new { x.UserId, x.Date });
            e.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
            // A category with transactions can't be deleted; archive it instead.
            e.HasOne(x => x.Category).WithMany(c => c.Transactions).HasForeignKey(x => x.CategoryId)
                .OnDelete(DeleteBehavior.Restrict);
            e.HasOne<AppUser>().WithMany().HasForeignKey(x => x.CreatedByUserId).OnDelete(DeleteBehavior.SetNull);
        });

        builder.Entity<RecurringTransaction>(e =>
        {
            e.HasIndex(x => new { x.UserId, x.IsActive, x.NextDueDate });
            // Generation advances NextDueDate; as a concurrency token, a second overlapping pass that read the same
            // value fails its UPDATE instead of re-inserting the same occurrences.
            e.Property(x => x.NextDueDate).IsConcurrencyToken();
            e.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
            // A category with recurring items can't be deleted; archive it instead.
            e.HasOne(x => x.Category).WithMany().HasForeignKey(x => x.CategoryId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<AppUser>().WithMany().HasForeignKey(x => x.CreatedByUserId).OnDelete(DeleteBehavior.SetNull);
            // Optional allocation targets; deleting the goal or debt clears the pointer but keeps the profile.
            e.HasOne(x => x.SavingsAccount).WithMany().HasForeignKey(x => x.SavingsAccountId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne(x => x.Debt).WithMany().HasForeignKey(x => x.DebtId).OnDelete(DeleteBehavior.SetNull);
        });

        builder.Entity<SavingsAccount>(e =>
        {
            e.HasIndex(x => new { x.UserId, x.IsArchived });
            e.Property(x => x.Name).HasMaxLength(100);
            // Running total updated read-modify-write; a stale writer fails its UPDATE instead of losing an update.
            e.Property(x => x.CurrentBalanceMinor).IsConcurrencyToken();
            e.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<SavingsContribution>(e =>
        {
            e.HasIndex(x => new { x.UserId, x.SavingsAccountId, x.Date });
            e.HasOne(x => x.SavingsAccount).WithMany(a => a.Contributions).HasForeignKey(x => x.SavingsAccountId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<Debt>(e =>
        {
            e.HasIndex(x => new { x.UserId, x.IsArchived });
            e.Property(x => x.Name).HasMaxLength(100);
            // Running total updated read-modify-write; a stale writer fails its UPDATE instead of losing an update.
            e.Property(x => x.CurrentBalanceMinor).IsConcurrencyToken();
            e.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<DebtPayment>(e =>
        {
            e.HasIndex(x => new { x.UserId, x.DebtId, x.Date });
            e.HasOne(x => x.Debt).WithMany(d => d.Payments).HasForeignKey(x => x.DebtId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<CarryOverPlan>(e =>
        {
            e.HasIndex(x => new { x.UserId, x.CategoryId }).IsUnique();
            e.HasOne(x => x.Category).WithMany().HasForeignKey(x => x.CategoryId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<CarryOverPlanMonth>(e =>
        {
            e.HasIndex(x => new { x.PlanId, x.Year, x.Month }).IsUnique();
            e.HasOne(x => x.Plan).WithMany(p => p.Months).HasForeignKey(x => x.PlanId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<BudgetMonthLock>(e =>
        {
            // At most one Lock row per (user, target month).
            e.HasIndex(x => new { x.UserId, x.Year, x.Month }).IsUnique();
            e.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<AppUser>().WithMany().HasForeignKey(x => x.LockedByUserId).OnDelete(DeleteBehavior.SetNull);
        });
    }
}
