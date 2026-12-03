using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using MyBudget.Features.BugReports.Domain;
using MyBudget.Features.Budgeting.Domain;
using MyBudget.Features.Debts.Domain;
using MyBudget.Features.Savings.Domain;
using MyBudget.Features.Sharing.Domain;
using MyBudget.Features.Vault.Domain;
using MyBudget.Security;

namespace MyBudget.Data;

public class AppDbContext(DbContextOptions<AppDbContext> options, IFieldProtector protector) : IdentityDbContext<AppUser>(options)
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
    public DbSet<BudgetShare> BudgetShares => Set<BudgetShare>();
    public DbSet<BudgetInvitation> BudgetInvitations => Set<BudgetInvitation>();
    public DbSet<SavingsAccountMember> SavingsAccountMembers => Set<SavingsAccountMember>();
    public DbSet<DebtMember> DebtMembers => Set<DebtMember>();
    public DbSet<JointBudget> JointBudgets => Set<JointBudget>();
    public DbSet<BudgetNotification> BudgetNotifications => Set<BudgetNotification>();
    public DbSet<UtilityAccount> UtilityAccounts => Set<UtilityAccount>();
    public DbSet<BugReport> BugReports => Set<BugReport>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        // Transparent column encryption: ciphertext at rest, plaintext in the CLR. Capturing `protector` is safe
        // because IFieldProtector is a singleton whose behaviour doesn't vary by instance. Decryption is
        // resilient: a row whose key was lost yields the Unreadable sentinel instead of throwing, so one locked
        // row can't fail a whole query; the API surfaces that entry as locked.
        var enc = new ValueConverter<string, string>(
            plaintext => protector.Protect(plaintext),
            ciphertext => protector.UnprotectOrSentinel(ciphertext));
        var encNullable = new ValueConverter<string?, string?>(
            plaintext => plaintext == null ? null : protector.Protect(plaintext),
            ciphertext => ciphertext == null ? null : protector.UnprotectOrSentinel(ciphertext));

        builder.Entity<AppUser>().Property(u => u.Theme).HasConversion<string>().HasMaxLength(32);
        builder.Entity<AppUser>().Property(u => u.TimeZone).HasMaxLength(Common.UserCalendar.MaxZoneIdLength);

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
            // Joint budget import tag: no FK on the joint budget (its row is deleted on leave, after rows are sent back).
            e.HasIndex(x => x.ImportedViaJointBudgetId);
            e.HasOne<Category>().WithMany().HasForeignKey(x => x.ImportedFromCategoryId).OnDelete(DeleteBehavior.SetNull);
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
            e.HasIndex(x => x.ImportedViaJointBudgetId);
            e.HasOne<Category>().WithMany().HasForeignKey(x => x.ImportedFromCategoryId).OnDelete(DeleteBehavior.SetNull);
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
            e.HasOne<AppUser>().WithMany().HasForeignKey(x => x.LedgerUserId).OnDelete(DeleteBehavior.SetNull);
            e.HasIndex(x => x.ImportedViaJointBudgetId);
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

        builder.Entity<SavingsAccountMember>(e =>
        {
            // At most one membership row per (goal, user).
            e.HasKey(x => new { x.SavingsAccountId, x.UserId });
            e.HasOne(x => x.SavingsAccount).WithMany(a => a.Members).HasForeignKey(x => x.SavingsAccountId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
            // "Which goals can this user see?" runs by UserId.
            e.HasIndex(x => x.UserId);
        });

        builder.Entity<DebtMember>(e =>
        {
            // At most one membership row per (debt, user).
            e.HasKey(x => new { x.DebtId, x.UserId });
            e.HasOne(x => x.Debt).WithMany(d => d.Members).HasForeignKey(x => x.DebtId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => x.UserId);
        });

        builder.Entity<BudgetShare>(e =>
        {
            // At most one share per (owner, member) pair; a second accept violates this instead of duplicating.
            e.HasKey(x => new { x.OwnerUserId, x.MemberUserId });
            e.HasOne(x => x.Owner).WithMany().HasForeignKey(x => x.OwnerUserId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Member).WithMany().HasForeignKey(x => x.MemberUserId).OnDelete(DeleteBehavior.Cascade);
            // "Whose budgets can this user see?" runs by MemberUserId.
            e.HasIndex(x => x.MemberUserId);
        });

        builder.Entity<BudgetInvitation>(e =>
        {
            e.HasOne(x => x.Inviter).WithMany().HasForeignKey(x => x.InviterUserId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => x.TokenHash).IsUnique();
            // "Already invited this email?" is keyed by inviter.
            e.HasIndex(x => new { x.InviterUserId, x.InviteeEmail });
            e.Property(x => x.InviteeEmail).HasMaxLength(254);
            e.Property(x => x.TokenHash).HasMaxLength(64);
        });

        builder.Entity<JointBudget>(e =>
        {
            e.HasOne(x => x.LedgerUser).WithMany().HasForeignKey(x => x.LedgerUserId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.PartnerUser).WithMany().HasForeignKey(x => x.PartnerUserId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.ProposedByUser).WithMany().HasForeignKey(x => x.ProposedByUserId).OnDelete(DeleteBehavior.Cascade);
            // Rows are deleted on decline, cancel and leave, so these enforce "one joint budget per side".
            e.HasIndex(x => x.LedgerUserId).IsUnique();
            e.HasIndex(x => x.PartnerUserId).IsUnique();
        });

        builder.Entity<BudgetNotification>(e =>
        {
            e.HasOne<AppUser>().WithMany().HasForeignKey(x => x.RecipientUserId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<AppUser>().WithMany().HasForeignKey(x => x.LedgerUserId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<AppUser>().WithMany().HasForeignKey(x => x.ActorUserId).OnDelete(DeleteBehavior.SetNull);
            e.Property(x => x.CategoryName).HasMaxLength(50);
            e.HasIndex(x => new { x.RecipientUserId, x.ReadAt, x.CreatedAt });
        });

        builder.Entity<UtilityAccount>(e =>
        {
            e.Property(x => x.AccountNumber).HasConversion(enc);
            e.Property(x => x.ContractNumber).HasConversion(encNullable);
            e.Property(x => x.Notes).HasConversion(encNullable);
            e.HasIndex(x => new { x.UserId, x.Provider });
            e.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<BugReport>(e =>
        {
            e.HasIndex(x => new { x.UserId, x.CreatedAt });
            e.HasIndex(x => x.Status);
            e.Property(x => x.Title).HasMaxLength(BugReport.TitleMaxLength);
            e.Property(x => x.Description).HasMaxLength(BugReport.DescriptionMaxLength);
            e.Property(x => x.Page).HasMaxLength(BugReport.PageMaxLength);
            e.Property(x => x.AppVersion).HasMaxLength(BugReport.AppVersionMaxLength);
            e.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });
    }
}
