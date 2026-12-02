using System.Security.Claims;
using MyBudget.Common;
using MyBudget.Features.Budgeting.Services;
using MyBudget.Features.Debts.Services;
using MyBudget.Features.Savings.Services;
using MyBudget.Features.Sharing.Services;

namespace MyBudget.Api;

public static partial class ApiEndpoints
{
    // The net-worth view: the Checking breakdown plus the caller's active goals and debts. Goals shared with the
    // caller are listed under `shared` but, like shared debts, belong to their owner's net worth, so every total
    // counts owned items only. Checking is the caller's ledger: a joint partner sees the joint budget's.
    private static void MapAccounts(RouteGroupBuilder api)
    {
        api.MapGet("/accounts", async (ClaimsPrincipal user, BudgetingService budgeting, SavingsService savings,
            DebtService debts, IJointBudgetResolver joint, CancellationToken ct) =>
        {
            var uid = UserId(user);
            var accessible = await savings.GetAccountsAsync(uid, ct);
            var owned = accessible.Where(s => s.IsOwned).ToList();
            var shared = accessible.Where(s => !s.IsOwned).ToList();
            var savingsTotal = owned.Sum(s => s.BalanceMinor);
            var checking = await budgeting.GetCheckingBreakdownAsync(await joint.GetLedgerUserIdAsync(uid, ct), ct);
            var totalAssets = checking.CheckingMinor + savingsTotal;
            var debtTotal = (await debts.GetDebtsAsync(uid, ct)).Where(d => d.IsOwned).Sum(d => d.BalanceMinor);

            return Results.Ok(new AccountsStateResponse(
                checking.CheckingMinor, checking.IncomeMinor, checking.ExpenseMinor, checking.NetToSavingsMinor,
                savingsTotal, totalAssets, debtTotal, totalAssets - debtTotal,
                owned.Select(ToResponse).ToList(), shared.Select(ToResponse).ToList()));
        });

        // Posts one variance transaction so the derived Checking balance matches a real figure. Unlike goals
        // and debts, Checking may be overdrawn, so a negative actual balance is accepted. Only transactions are
        // written (no balance row), so there is no concurrency token to lose a race on. A joint partner
        // reconciles the joint ledger's Checking, with themselves stamped as the creator.
        api.MapPost("/accounts/reconcile-checking", async (ReconcileRequest req, ClaimsPrincipal user,
            TransactionService txns, IJointBudgetResolver joint, CancellationToken ct) =>
        {
            if (req.ActualBalance is not { } actual)
                return BadInput("Enter the actual balance.");
            if (req.Date is not { } date)
                return BadInput("Pick a date.");
            if (!Money.TryToMinor(actual, out var actualMinor, out var error))
                return BadInput(error);
            var uid = UserId(user);
            return await txns.ReconcileCheckingBalanceAsync(await joint.GetLedgerUserIdAsync(uid, ct), actualMinor, date, uid, ct)
                ? Results.NoContent()
                : BadInput("Couldn't reconcile checking.");
        }).AddEndpointFilter<AntiforgeryFilter>();
    }
}
