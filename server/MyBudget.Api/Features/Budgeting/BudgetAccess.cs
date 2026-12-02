namespace MyBudget.Features.Budgeting;

/// <summary>
/// Owner guard. In this slice every Budget owner is the caller: a null/empty owner id or the caller's
/// own id is allowed, anything else is forbidden. (Sharing will replace this guard.)
/// </summary>
public static class BudgetAccess
{
    public static bool IsOwnBudget(string userId, string? ownerId) =>
        string.IsNullOrEmpty(ownerId) || ownerId == userId;

    /// <summary>403 ProblemDetails body, so a status-code page can't swap a bare 403 for an HTML page.</summary>
    public static IResult Forbidden() => Results.Problem(
        statusCode: StatusCodes.Status403Forbidden,
        title: "Forbidden",
        detail: "You don't have access to that budget.");
}
