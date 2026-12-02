using System.Globalization;
using MyBudget.Common;
using MyBudget.Features.Sharing.Domain;

namespace MyBudget.Features.Sharing.Services;

/// <summary>Builds the display text for a <see cref="BudgetNotification"/> on the server, so clients never
/// see raw ids and an actor's email can never leak into the copy.</summary>
public static class BudgetNotificationText
{
    private static readonly CultureInfo Us = CultureInfo.GetCultureInfo("en-US");

    public static string Build(BudgetNotification n, string actorName, string? currentCategoryName, DateOnly today)
    {
        var a = actorName;
        var cat = n.CategoryName ?? "a category";
        return n.Kind switch
        {
            BudgetNotificationKind.CapChanged => CapText(n, a, cat, today),
            BudgetNotificationKind.DefaultChanged => (n.NewMinor ?? 0) == 0
                ? $"{a} removed {cat}'s monthly default"
                : $"{a} set {cat}'s monthly default to {Fmt(n.NewMinor!.Value)}"
                  + (n.OldMinor is > 0 ? $" (was {Fmt(n.OldMinor.Value)})" : ""),
            BudgetNotificationKind.CopiedPrevious => $"{a} copied last month's budgets into {Month(n, today)}",
            BudgetNotificationKind.CategoryAdded => n.CategoryName is null
                ? $"{a} added a category"
                : $"{a} added the {n.CategoryName} category",
            BudgetNotificationKind.CategoryRenamed => $"{a} renamed {cat} to {currentCategoryName ?? "a new name"}",
            BudgetNotificationKind.CategoryArchived => $"{a} archived {cat}",
            BudgetNotificationKind.CategoryRestored => $"{a} restored {cat}",
            BudgetNotificationKind.JointProposed => $"{a} invited you to share one budget",
            BudgetNotificationKind.JointAccepted => $"{a} accepted — you now share one budget",
            BudgetNotificationKind.JointDeclined => $"{a} declined the joint budget",
            BudgetNotificationKind.JointLeft => $"{a} left the joint budget",
            _ => $"{a} changed the budget",
        };
    }

    private static string CapText(BudgetNotification n, string a, string cat, DateOnly today)
    {
        var month = Month(n, today);
        var now = n.NewMinor ?? 0;
        if (now == 0) return $"{a} cleared the {cat} budget for {month}";
        return $"{a} set {cat} to {Fmt(now)} for {month}" + (n.OldMinor is { } o ? $" (was {Fmt(o)})" : "");
    }

    private static string Fmt(long minor) =>
        Money.FromMinor(minor).ToString(minor % 100 == 0 ? "C0" : "C2", Us);

    private static string Month(BudgetNotification n, DateOnly today)
    {
        if (n.Year is not { } y || n.Month is not { } m || m is < 1 or > 12) return "this month";
        var name = CultureInfo.InvariantCulture.DateTimeFormat.GetMonthName(m);
        return y != today.Year ? $"{name} {y}" : name;
    }
}
