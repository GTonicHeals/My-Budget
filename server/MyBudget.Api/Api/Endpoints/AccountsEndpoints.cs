using System.Security.Claims;
using MyBudget.Common;
using MyBudget.Features.Budgeting.Services;
using MyBudget.Features.Debts.Services;
using MyBudget.Features.Savings.Services;

namespace MyBudget.Api;

public static partial class ApiEndpoints
{
    // The net-worth view: Checking breakdown plus the caller's own active goals and debts. Sharing is not
    // ported yet, so everything listed is owned and `shared` is empty.
    private static void MapAccounts(RouteGroupBuilder api)
    {
        api.MapGet("/accounts", async (ClaimsPrincipal user, BudgetingService budgeting, SavingsService savings,
            DebtService debts, CancellationToken ct) =>
        {
            var uid = UserId(user);
            var owned = (await savings.GetAccountsAsync(uid, ct)).Where(s => s.IsOwned).ToList();
            var savingsTotal = owned.Sum(s => s.BalanceMinor);
            var checking = await budgeting.GetCheckingBreakdownAsync(uid, ct);
            var totalAssets = checking.CheckingMinor + savingsTotal;
            var debtTotal = (await debts.GetDebtsAsync(uid, ct)).Where(d => d.IsOwned).Sum(d => d.BalanceMinor);

            return Results.Ok(new AccountsStateResponse(
                checking.CheckingMinor, checking.IncomeMinor, checking.ExpenseMinor, checking.NetToSavingsMinor,
                savingsTotal, totalAssets, debtTotal, totalAssets - debtTotal,
                owned.Select(ToResponse).ToList(), []));
        });

        // Posts one variance transaction so the derived Checking balance matches a real figure. Unlike goals
        // and debts, Checking may be overdrawn, so a negative actual balance is accepted. Only transactions are
        // written (no balance row), so there is no concurrency token to lose a race on.
        api.MapPost("/accounts/reconcile-checking", async (ReconcileRequest req, ClaimsPrincipal user,
            TransactionService txns, CancellationToken ct) =>
        {
            if (req.ActualBalance is not { } actual)
                return BadInput("Enter the actual balance.");
            if (req.Date is not { } date)
                return BadInput("Pick a date.");
            if (!Money.TryToMinor(actual, out var actualMinor, out var error))
                return BadInput(error);
            return await txns.ReconcileCheckingBalanceAsync(UserId(user), actualMinor, date, ct: ct)
                ? Results.NoContent()
                : BadInput("Couldn't reconcile checking.");
        }).AddEndpointFilter<AntiforgeryFilter>();
    }
}
