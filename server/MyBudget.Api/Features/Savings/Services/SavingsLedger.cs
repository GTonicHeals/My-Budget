using System.Globalization;
using Microsoft.EntityFrameworkCore;
using MyBudget.Common;
using MyBudget.Data;
using MyBudget.Features.Budgeting.Domain;

namespace MyBudget.Features.Savings.Services;

/// <summary>
/// Shared helpers for the savings and transfer services. The "Savings Transfer" category is only a label
/// for the mirrored ledger rows; those rows are typed <see cref="TransactionType.Transfer"/>, so they are
/// excluded from income and spending whatever the category's kind.
/// </summary>
internal static class SavingsLedger
{
    public const string TransferCategoryName = "Savings Transfer";

    /// <summary>
    /// Finds (or creates, tracked but unsaved) the per-user transfer category. The caller attaches it via a
    /// Transaction navigation so it persists in the same SaveChanges.
    /// </summary>
    public static async Task<Category> EnsureTransferCategoryAsync(AppDbContext db, string userId, CancellationToken ct)
    {
        var existing = await db.Categories.FirstOrDefaultAsync(c => c.UserId == userId && c.Name == TransferCategoryName, ct);
        if (existing is not null)
            return existing;

        var category = new Category
        {
            UserId = userId,
            Name = TransferCategoryName,
            Kind = CategoryKind.Expense,
            ColorHex = "#0EA5E9",
            Icon = "savings",
        };
        db.Categories.Add(category);
        return category;
    }

    /// <summary>A culture-independent dollar figure for user-facing messages, e.g. "$50.00" or "-$5.00".</summary>
    public static string FormatMoney(long minor) =>
        (minor < 0 ? "-$" : "$") + Math.Abs(Money.FromMinor(minor)).ToString("N2", CultureInfo.InvariantCulture);
}
