using MyBudget.Data;

namespace MyBudget.Features.Budgeting.Domain;

/// <summary>A planned monthly spending cap (Cap) for a single category.</summary>
public class Budget
{
    public int Id { get; set; }
    public string UserId { get; set; } = default!;
    public int CategoryId { get; set; }

    public int Year { get; set; }
    public int Month { get; set; }       // 1-12

    /// <summary>
    /// The baseline Cap for this category/month, in cents. Without <see cref="EnableCarryOver"/> this is
    /// the effective cap; with it, the effective cap is this plus any Carry-over from prior months
    /// (computed at read time, never stored).
    /// </summary>
    public long LimitMinor { get; set; }

    /// <summary>When true, unspent funds from prior months roll forward (Carry-over) and overspend reduces the cap, floored at 0.</summary>
    public bool EnableCarryOver { get; set; }

    public Category Category { get; set; } = default!;
    public AppUser User { get; set; } = default!;
}
