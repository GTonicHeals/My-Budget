using MyBudget.Data;

namespace MyBudget.Features.Budgeting.Domain;

public enum CategoryKind { Expense = 0, Income = 1 }

/// <summary>
/// Zero-based budgeting group an expense category belongs to (Essentials / Lifestyle / Goals).
/// Income categories ignore it.
/// </summary>
public enum BudgetGroup { Essentials = 0, Lifestyle = 1, Goals = 2 }

/// <summary>A user-owned budgeting category (e.g. Groceries, Salary).</summary>
public class Category
{
    public int Id { get; set; }
    public string UserId { get; set; } = default!;
    public string Name { get; set; } = default!;
    public CategoryKind Kind { get; set; }
    public string? ColorHex { get; set; }
    public string? Icon { get; set; }
    public bool IsArchived { get; set; }

    /// <summary>Zero-based grouping; only meaningful for <see cref="CategoryKind.Expense"/> categories.</summary>
    public BudgetGroup Group { get; set; } = BudgetGroup.Essentials;

    /// <summary>
    /// Optional Default cap for this category, in cents (0 = none). Any month without an explicit
    /// <see cref="Budget"/> row (Cap) falls back to this amount. <see cref="DefaultBudgetCarryOver"/>
    /// carries the Carry-over toggle with it.
    /// </summary>
    public long DefaultBudgetMinor { get; set; }

    /// <summary>Whether the Default cap behaves as a Carry-over cap.</summary>
    public bool DefaultBudgetCarryOver { get; set; }

    /// <summary>Opt-in weekly view on the Budgets page. Expense categories only.</summary>
    public bool ShowWeekly { get; set; }

    public AppUser User { get; set; } = default!;
    public ICollection<Transaction> Transactions { get; set; } = [];
}
