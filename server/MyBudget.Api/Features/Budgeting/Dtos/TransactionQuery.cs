using MyBudget.Features.Budgeting.Domain;

namespace MyBudget.Features.Budgeting.Dtos;

/// <summary>Sortable columns for the transactions ledger grid.</summary>
public enum TransactionSortColumn { Date, Amount, Category, Merchant, Description }

/// <summary>One sort instruction: a column and its direction. Multiple compose into a tie-broken order.</summary>
public sealed record TransactionSort(TransactionSortColumn Column, bool Descending);

/// <summary>
/// A request for one page of a Budget owner's transactions: pagination, an ordered list of sorts, and
/// optional filters. Everything is applied in SQL so the ledger scales past what fits in memory.
/// <see cref="Page"/> is zero-based; an empty/null <see cref="Sorts"/> falls back to newest-first by date.
/// </summary>
public sealed record TransactionQuery(
    int Page,
    int PageSize,
    IReadOnlyList<TransactionSort>? Sorts = null,
    string? Search = null,       // substring over Description / Merchant
    int? CategoryId = null,
    DateOnly? DateFrom = null,   // inclusive
    DateOnly? DateTo = null,     // inclusive
    CategoryKind? Kind = null);  // restrict to income- or expense-kind categories
