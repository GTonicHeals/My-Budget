namespace MyBudget.Features.Sharing.Domain;

/// <summary>What happened in a joint budget.</summary>
public enum BudgetNotificationKind
{
    CapChanged = 0,
    DefaultChanged = 1,
    CopiedPrevious = 2,
    CategoryAdded = 3,
    CategoryRenamed = 4,
    CategoryArchived = 5,
    CategoryRestored = 6,
    JointProposed = 7,
    JointAccepted = 8,
    JointDeclined = 9,
    JointLeft = 10,
}

/// <summary>An in-app notification to one partner about a change the other made to a joint budget.</summary>
public sealed class BudgetNotification
{
    public int Id { get; set; }
    public string RecipientUserId { get; set; } = default!;

    /// <summary>The partner who made the change; null if that user was deleted.</summary>
    public string? ActorUserId { get; set; }
    public string LedgerUserId { get; set; } = default!;
    public BudgetNotificationKind Kind { get; set; }
    public int? CategoryId { get; set; }

    /// <summary>Snapshot of the category name at the time (max 50); null when not category-related.</summary>
    public string? CategoryName { get; set; }
    public int? Year { get; set; }
    public int? Month { get; set; }
    public long? OldMinor { get; set; }
    public long? NewMinor { get; set; }
    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>When the recipient read it; null = unread.</summary>
    public DateTimeOffset? ReadAt { get; set; }
}
