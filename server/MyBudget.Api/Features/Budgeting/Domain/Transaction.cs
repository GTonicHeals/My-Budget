using MyBudget.Data;

namespace MyBudget.Features.Budgeting.Domain;

/// <summary>
/// Classifies a transaction. <see cref="Standard"/> rows count toward income/expense totals;
/// <see cref="Transfer"/> rows are internal movements and are excluded so they never skew income,
/// expenses or net.
/// </summary>
public enum TransactionType
{
    Standard = 0,
    Transfer = 1,
}

/// <summary>A single income or expense entry. Amount is stored in integer minor units (cents).</summary>
public class Transaction
{
    public int Id { get; set; }
    public string UserId { get; set; } = default!;
    public int CategoryId { get; set; }

    public long AmountMinor { get; set; }
    public string Currency { get; set; } = "CAD";
    public DateOnly Date { get; set; }
    public TransactionType Type { get; set; } = TransactionType.Standard;
    public string? Description { get; set; }
    public string? Merchant { get; set; }

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>
    /// The user who logged this row when it isn't the Budget owner (<see cref="UserId"/>). Null = the
    /// owner themself. Set null if that user is deleted.
    /// </summary>
    public string? CreatedByUserId { get; set; }

    public Category Category { get; set; } = default!;
    public AppUser User { get; set; } = default!;
}
