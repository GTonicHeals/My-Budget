using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using MyBudget.Data;
using MyBudget.Features.Budgeting.Domain;
using MyBudget.Features.Budgeting.Dtos;
using MyBudget.Features.Budgeting.Services;
using MyBudget.Features.Sharing.Services;

namespace MyBudget.Api;

public static partial class ApiEndpoints
{
    // The Reports view: category trend vs baseline, merchants, weekday pattern, this month's pace vs budget,
    // ranked insights, plus the recurring "drip" and repeat-purchase habits. Read-only, anchored to the
    // ledger owner's today (not the topbar month), and read from the caller's ledger (the joint ledger for an Active partner).
    private static void MapReports(RouteGroupBuilder api)
    {
        api.MapGet("/reports", async (int? months, ClaimsPrincipal user, SpendingAnalysisService analysis,
            BudgetingService budgeting, RecurringTransactionService recurring, IJointBudgetResolver joint,
            IDbContextFactory<AppDbContext> dbFactory, TimeProvider clock, CancellationToken ct) =>
        {
            var ledger = await joint.GetLedgerUserIdAsync(UserId(user), ct);
            var n = Math.Clamp(months ?? 6, 3, 12);
            var asOf = await TodayForAsync(dbFactory, clock, ledger, ct);

            var subscriptions = (await recurring.GetAllAsync(ledger, ct))
                .Where(r => r.IsActive && r.Category?.Kind == CategoryKind.Expense)
                .Select(r => new ReportSubscription(
                    !string.IsNullOrWhiteSpace(r.Description) ? r.Description! : r.Category?.Name ?? "Subscription",
                    NormaliseToMonthlyMinor(r.AmountMinor, r.Frequency),
                    FrequencyLabel(r.Frequency)))
                .OrderByDescending(s => s.MonthlyCostMinor)
                .ToList();

            var habits = (await budgeting.GetMicroHabitsAsync(ledger, 90, ct))
                .Select(h => new ReportHabit(h.Description, h.Occurrences, h.MonthlyCostMinor, h.AnnualCostMinor))
                .ToList();

            var result = await analysis.AnalyseAsync(ledger, n, asOf, subscriptions, ct);
            return Results.Ok(result with { Habits = habits, MonthlyHabitsMinor = habits.Sum(h => h.MonthlyCostMinor) });
        });
    }

    // A recurring expense's monthly cash impact: weekly x 52/12, bi-weekly x 26/12, monthly x 1, annually / 12.
    private static long NormaliseToMonthlyMinor(long amountMinor, RecurrenceFrequency frequency)
    {
        double monthly = frequency switch
        {
            RecurrenceFrequency.Weekly => amountMinor * (52d / 12d),
            RecurrenceFrequency.BiWeekly => amountMinor * (26d / 12d),
            RecurrenceFrequency.Monthly => amountMinor,
            RecurrenceFrequency.Annually => amountMinor / 12d,
            _ => 0,
        };
        return (long)Math.Round(monthly, MidpointRounding.AwayFromZero);
    }

    private static string FrequencyLabel(RecurrenceFrequency frequency) => frequency switch
    {
        RecurrenceFrequency.Weekly => "Weekly",
        RecurrenceFrequency.BiWeekly => "Bi-weekly",
        RecurrenceFrequency.Monthly => "Monthly",
        RecurrenceFrequency.Annually => "Annually",
        _ => frequency.ToString(),
    };
}
