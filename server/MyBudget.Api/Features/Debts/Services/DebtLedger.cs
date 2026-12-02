using Microsoft.EntityFrameworkCore;
using MyBudget.Data;
using MyBudget.Features.Budgeting.Domain;

namespace MyBudget.Features.Debts.Services;

/// <summary>
/// Shared helpers for debt payments. The "Debt Payment" category is only a label for the mirrored ledger rows,
/// which are typed <see cref="TransactionType.Transfer"/> so they stay out of income and spending whatever the
/// category's kind.
/// </summary>
internal static class DebtLedger
{
    public const string PaymentCategoryName = "Debt Payment";

    /// <summary>
    /// Finds (or creates, tracked but unsaved) the per-user debt-payment category. The caller attaches it via a
    /// Transaction navigation so it persists in the same SaveChanges.
    /// </summary>
    public static async Task<Category> EnsurePaymentCategoryAsync(AppDbContext db, string userId, CancellationToken ct)
    {
        var existing = await db.Categories.FirstOrDefaultAsync(c => c.UserId == userId && c.Name == PaymentCategoryName, ct);
        if (existing is not null)
            return existing;

        var category = new Category
        {
            UserId = userId,
            Name = PaymentCategoryName,
            Kind = CategoryKind.Expense,
            ColorHex = "#EF4444",
            Icon = "credit_card",
        };
        db.Categories.Add(category);
        return category;
    }
}
