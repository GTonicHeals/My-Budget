namespace MyBudget.Common;

/// <summary>
/// One page of a larger result set: the rows for the requested page plus the total row count across
/// the whole (filtered) set, so a pager can show "page X of N".
/// </summary>
public sealed record PagedResult<T>(IReadOnlyList<T> Items, int TotalItems);
