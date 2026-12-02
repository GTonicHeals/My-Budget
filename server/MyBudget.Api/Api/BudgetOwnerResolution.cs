using MyBudget.Features.Sharing.Services;

namespace MyBudget.Api;

public static partial class ApiEndpoints
{
    // Joint budget 403: a ProblemDetails body, so a status-code page can't swap a bare 403 for an HTML page
    // (which, on a POST, surfaces as a misleading 400).
    internal static IResult NoBudgetAccess() => Results.Problem(
        statusCode: StatusCodes.Status403Forbidden, title: "Forbidden",
        detail: "You don't have access to that budget.");

    // Ledger = the caller's default ledger (the joint ledger for an Active partner, else the caller).
    // Owner = the ledger a request targets: an empty ownerId, or the caller's own id, means the default; any
    // other id is an explicit owner, gated by its BudgetShare in the service.
    private static async Task<(string Ledger, string Owner)> ResolveOwnerAsync(
        IJointBudgetResolver joint, string uid, string? ownerId, CancellationToken ct)
    {
        var ledger = await joint.GetLedgerUserIdAsync(uid, ct);
        var owner = string.IsNullOrEmpty(ownerId) || ownerId == uid ? ledger : ownerId;
        return (ledger, owner);
    }
}
