using Microsoft.AspNetCore.Identity;

namespace MyBudget.Data;

/// <summary>An account. Each user owns exactly one budget (the Budget owner is the user).</summary>
public class AppUser : IdentityUser
{
    public string? DisplayName { get; set; }

    /// <summary>Saved appearance choice; stored as the enum name.</summary>
    public ThemeChoice Theme { get; set; } = ThemeChoiceExtensions.Default;

    /// <summary>When on, next month's budget is Locked automatically.</summary>
    public bool AutoLockNextMonthBudget { get; set; }

    /// <summary>The Budget owner the Budgets page opens on by default; null = own budget. Loose pointer, no FK.</summary>
    public string? DefaultBudgetViewUserId { get; set; }

    /// <summary>The Budget owner new transactions are logged into by default; null = own budget. Loose pointer, no FK.</summary>
    public string? DefaultTransactionBudgetOwnerId { get; set; }

    /// <summary>The Money app version (major.minor, e.g. "1.0") whose what's-new card this user last dismissed; null = never seen.</summary>
    public string? LastSeenMoneyVersion { get; set; }

    /// <summary>IANA time zone the user's calendar follows (see <see cref="Common.UserCalendar"/>), synced from the browser; null = UTC.</summary>
    public string? TimeZone { get; set; }
}
