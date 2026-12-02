using MyBudget.Features.Budgeting.Domain;
using MyBudget.Features.Sharing.Domain;

namespace MyBudget.Tests.Infrastructure;

/// <summary>Seeds an Active joint budget: budget owner "Alex", partner "Sam", plus an unrelated stranger.</summary>
public static class JointSeed
{
    public sealed record Joint(string Ledger, string Partner, string Stranger, int GroceriesId, int SalaryId);

    public static async Task<Joint> SeedActiveAsync(ApiTestHost h, string prefix)
    {
        var ledger = $"{prefix}-ledger";
        var partner = $"{prefix}-partner";
        var stranger = $"{prefix}-stranger";
        Category groceries = null!, salary = null!;
        await h.SeedAsync(db =>
        {
            var l = TestData.User(ledger); l.DisplayName = "Alex";
            var p = TestData.User(partner); p.DisplayName = "Sam";
            var s = TestData.User(stranger); s.DisplayName = "Stranger";
            db.Users.AddRange(l, p, s);
            db.BudgetShares.Add(new BudgetShare
            {
                OwnerUserId = ledger, MemberUserId = partner, Role = BudgetRole.Editor, GrantedAt = DateTimeOffset.UnixEpoch,
            });
            db.JointBudgets.Add(new JointBudget
            {
                LedgerUserId = ledger, PartnerUserId = partner, ProposedByUserId = ledger,
                Status = JointBudgetStatus.Active, CreatedAt = DateTimeOffset.UnixEpoch, AcceptedAt = DateTimeOffset.UnixEpoch,
            });
            groceries = new Category { UserId = ledger, Name = "Groceries", Kind = CategoryKind.Expense };
            salary = new Category { UserId = ledger, Name = "Salary", Kind = CategoryKind.Income };
            db.Categories.AddRange(groceries, salary,
                new Category { UserId = partner, Name = "P-Food", Kind = CategoryKind.Expense });
            return Task.CompletedTask;
        });
        return new Joint(ledger, partner, stranger, groceries.Id, salary.Id);
    }
}
