using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MyBudget.Data;
using MyBudget.Features.Budgeting.Domain;
using MyBudget.Features.Budgeting.Services;
using MyBudget.Tests.Infrastructure;

namespace MyBudget.Tests.Budgeting;

/// <summary>
/// Checking reconcile (<see cref="TransactionService.ReconcileCheckingBalanceAsync"/>): variance sign picks
/// the category kind, Checking lands on the target, a zero variance is a no-op, and re-running is idempotent.
/// </summary>
public class ReconciliationTests(SqliteInMemoryFixture fx) : IClassFixture<SqliteInMemoryFixture>
{
    private static readonly TimeProvider Clock = new FixedTimeProvider(new DateTimeOffset(2026, 6, 9, 12, 0, 0, TimeSpan.Zero));
    private static readonly DateOnly Today = new(2026, 6, 9);

    private TransactionService NewService() => new(fx, Clock, new BudgetingService(fx, Clock));
    private Task<long> CheckingAsync(string user) => new BudgetingService(fx, Clock).GetCheckingBalanceMinorAsync(user);

    private async Task SeedAsync(string user, long openingCheckingMinor)
    {
        await using var ctx = fx.NewContext();
        ctx.Users.Add(new AppUser { Id = user, UserName = user, NormalizedUserName = user.ToUpperInvariant() });
        var salary = new Category { UserId = user, Name = "Salary", Kind = CategoryKind.Income };
        ctx.Categories.Add(salary);
        await ctx.SaveChangesAsync();
        ctx.Transactions.Add(new Transaction
        {
            UserId = user, CategoryId = salary.Id, AmountMinor = openingCheckingMinor, Currency = "CAD",
            Date = Today.AddDays(-10), Type = TransactionType.Standard, Description = "Opening",
        });
        await ctx.SaveChangesAsync();
    }

    [Fact]
    public async Task Positive_variance_posts_an_income_true_up_so_checking_matches_the_statement()
    {
        await SeedAsync("rec-found", 200_000);

        (await NewService().ReconcileCheckingBalanceAsync("rec-found", 205_000, Today)).Should().BeTrue();

        (await CheckingAsync("rec-found")).Should().Be(205_000);
        await using var ctx = fx.NewContext();
        var adj = await ctx.Transactions.Include(t => t.Category)
            .SingleAsync(t => t.UserId == "rec-found" && t.Description == TransactionService.ReconciliationDescription);
        adj.AmountMinor.Should().Be(5_000);
        adj.Category.Kind.Should().Be(CategoryKind.Income);
        adj.Category.IsArchived.Should().BeTrue("reconciliation categories stay out of normal pickers");
    }

    [Fact]
    public async Task Negative_variance_posts_an_expense_true_up_so_checking_matches_the_statement()
    {
        await SeedAsync("rec-lost", 200_000);

        (await NewService().ReconcileCheckingBalanceAsync("rec-lost", 198_000, Today)).Should().BeTrue();

        (await CheckingAsync("rec-lost")).Should().Be(198_000);
        await using var ctx = fx.NewContext();
        var adj = await ctx.Transactions.Include(t => t.Category)
            .SingleAsync(t => t.UserId == "rec-lost" && t.Description == TransactionService.ReconciliationDescription);
        adj.AmountMinor.Should().Be(2_000);
        adj.Category.Kind.Should().Be(CategoryKind.Expense);
    }

    [Fact]
    public async Task Zero_variance_is_a_no_op()
    {
        await SeedAsync("rec-insync", 200_000);

        (await NewService().ReconcileCheckingBalanceAsync("rec-insync", 200_000, Today)).Should().BeTrue();

        await using var ctx = fx.NewContext();
        (await ctx.Transactions.AnyAsync(t => t.UserId == "rec-insync"
                && t.Description == TransactionService.ReconciliationDescription)).Should().BeFalse();
        (await ctx.Categories.AnyAsync(c => c.UserId == "rec-insync" && c.IsArchived)).Should().BeFalse();
    }

    [Fact]
    public async Task Reconciling_twice_to_the_same_statement_is_idempotent()
    {
        await SeedAsync("rec-twice", 200_000);
        var svc = NewService();

        await svc.ReconcileCheckingBalanceAsync("rec-twice", 198_000, Today);
        await svc.ReconcileCheckingBalanceAsync("rec-twice", 198_000, Today);

        (await CheckingAsync("rec-twice")).Should().Be(198_000);
        await using var ctx = fx.NewContext();
        (await ctx.Transactions.CountAsync(t => t.UserId == "rec-twice"
                && t.Description == TransactionService.ReconciliationDescription)).Should().Be(1);
    }

    [Fact]
    public async Task Variance_category_is_reused_across_reconciles()
    {
        await SeedAsync("rec-reuse", 200_000);
        var svc = NewService();

        await svc.ReconcileCheckingBalanceAsync("rec-reuse", 198_000, Today);
        await svc.ReconcileCheckingBalanceAsync("rec-reuse", 190_000, Today);

        await using var ctx = fx.NewContext();
        (await ctx.Categories.CountAsync(c => c.UserId == "rec-reuse" && c.Name == TransactionService.ReconciliationDebitCategoryName))
            .Should().Be(1);
    }
}
