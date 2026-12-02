namespace MyBudget.Api;

// Request/response records for the savings goal, debt and accounts endpoints. Property names are the wire
// contract (camelCase JSON, enums as strings) and must match src/api/types.ts. Money fields ending in
// "Minor" are integer cents; request amounts are dollars.

/// <summary>One savings goal with its derived progress figures. <c>Progress</c> and <c>RemainingMinor</c> are null without a target.</summary>
public sealed record SavingsAccountResponse(
    int Id, string Name, long BalanceMinor, long? TargetMinor, double? Progress,
    long? RemainingMinor, bool IsOwned, bool IsArchived, string Currency);

/// <summary>A goal the caller can fund. <c>OwnerDisplayName</c> names the owner of a shared goal and is null for the caller's own.</summary>
public sealed record TransferDestinationResponse(int Id, string Name, bool IsOwned, string? OwnerDisplayName);

/// <summary>One row of a goal's activity. <c>Source</c> is the enum name (Manual, Transfer, ...).</summary>
public sealed record SavingsContributionResponse(int Id, long AmountMinor, DateOnly Date, string Source, string? Note);

/// <summary>The whole Savings page: active and archived goals, the Checking balance, and the fundable destinations.</summary>
public sealed record SavingsStateResponse(
    IReadOnlyList<SavingsAccountResponse> Accounts, IReadOnlyList<SavingsAccountResponse> Archived,
    long CheckingMinor, IReadOnlyList<TransferDestinationResponse> Destinations);

/// <summary>Create or edit a goal. A null or 0 <c>Target</c> means an open-ended goal.</summary>
public sealed record SaveSavingsRequest(string? Name, decimal? Target);

public sealed record AdjustSavingsRequest(decimal Amount, DateOnly? Date, bool IsWithdrawal, string? Note);

/// <summary>Edit an existing manual deposit or withdrawal.</summary>
public sealed record UpdateSavingsContributionRequest(decimal Amount, DateOnly? Date, bool IsWithdrawal, string? Note);

/// <summary>True-up a stored balance to a real-world figure (goals, debts and Checking). Both fields are nullable so an absent one is a 400, not a silent 0 or 0001-01-01.</summary>
public sealed record ReconcileRequest(decimal? ActualBalance, DateOnly? Date);

public enum TransferSourceKind { Checking, Savings }

/// <summary>Move funds from Checking or from a goal into a goal. <c>FromAccountId</c> is ignored for Checking.</summary>
public sealed record SavingsTransferRequest(
    TransferSourceKind SourceKind, int FromAccountId, int ToAccountId, decimal Amount, string? Memo);

/// <summary>One debt with its derived payoff figures. <c>Milestone</c> is the enum name; <c>EstimatedPayoffDate</c> is null without recurring payments.</summary>
public sealed record DebtResponse(
    int Id, string Name, long BalanceMinor, long OriginalMinor, long PaidOffMinor, double? Progress,
    bool IsPaidOff, string Milestone, DateOnly? EstimatedPayoffDate, bool IsOwned, bool IsArchived, string Currency);

/// <summary>One row of a debt's payment history. <c>Source</c> is the enum name (Manual, Paycheck, Reconciliation).</summary>
public sealed record DebtPaymentResponse(int Id, long AmountMinor, DateOnly Date, string Source, string? Note);

/// <summary>The whole Debts page: the caller's own debts, debts shared with them, and their own archived debts.</summary>
public sealed record DebtStateResponse(
    IReadOnlyList<DebtResponse> Owned, IReadOnlyList<DebtResponse> Shared, IReadOnlyList<DebtResponse> Archived);

/// <summary>Create or edit a debt. A null <c>CurrentBalance</c> starts at (create) or keeps (edit) the balance.</summary>
public sealed record SaveDebtRequest(string? Name, decimal OriginalPrincipal, decimal? CurrentBalance);

/// <summary>Record a manual payment (clamped to the remaining balance).</summary>
public sealed record PayDebtRequest(decimal Amount, DateOnly? Date, string? Note);

/// <summary>Edit an existing manual payment.</summary>
public sealed record UpdateDebtPaymentRequest(decimal Amount, DateOnly? Date, string? Note);

/// <summary>The net-worth view: Checking breakdown, owned goal and debt totals, and the goals themselves. <c>Shared</c> lists goals shared with the caller, which no total counts.</summary>
public sealed record AccountsStateResponse(
    long CheckingMinor, long LifetimeIncomeMinor, long LifetimeExpenseMinor, long NetToSavingsMinor,
    long SavingsTotalMinor, long TotalAssetsMinor, long DebtTotalMinor, long NetWorthMinor,
    IReadOnlyList<SavingsAccountResponse> Owned, IReadOnlyList<SavingsAccountResponse> Shared);
