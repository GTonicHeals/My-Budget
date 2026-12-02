namespace MyBudget.Api;

// Request/response records for the savings goal, debt and accounts endpoints. Property names are the wire
// contract (camelCase JSON, enums as strings) and must match src/api/types.ts. Money fields ending in
// "Minor" are integer cents; request amounts are dollars.

/// <summary>One savings goal with its derived progress figures. <c>Progress</c> and <c>RemainingMinor</c> are null without a target.</summary>
public sealed record SavingsAccountResponse(
    int Id, string Name, long BalanceMinor, long? TargetMinor, double? Progress,
    long? RemainingMinor, bool IsOwned, bool IsArchived, string Currency);

/// <summary>A goal the caller can fund. <c>OwnerDisplayName</c> is null until sharing exists.</summary>
public sealed record TransferDestinationResponse(int Id, string Name, bool IsOwned, string? OwnerDisplayName);

/// <summary>One row of a goal's activity. <c>Source</c> is the enum name (Manual, Transfer, ...).</summary>
public sealed record SavingsContributionResponse(int Id, long AmountMinor, DateOnly Date, string Source, string? Note);

/// <summary>The whole Savings page: active and archived goals, the Checking balance, and the fundable destinations.</summary>
public sealed record SavingsStateResponse(
    IReadOnlyList<SavingsAccountResponse> Accounts, IReadOnlyList<SavingsAccountResponse> Archived,
    long CheckingMinor, IReadOnlyList<TransferDestinationResponse> Destinations);

/// <summary>Create or edit a goal. A null or 0 <c>Target</c> means an open-ended goal.</summary>
public sealed record SaveSavingsRequest(string? Name, decimal? Target);

public sealed record AdjustSavingsRequest(decimal Amount, DateOnly Date, bool IsWithdrawal, string? Note);

/// <summary>Edit an existing manual deposit or withdrawal.</summary>
public sealed record UpdateSavingsContributionRequest(decimal Amount, DateOnly Date, bool IsWithdrawal, string? Note);

/// <summary>True-up a stored balance to a real-world figure (goals, debts and Checking).</summary>
public sealed record ReconcileRequest(decimal ActualBalance, DateOnly Date);

public enum TransferSourceKind { Checking, Savings }

/// <summary>Move funds from Checking or from a goal into a goal. <c>FromAccountId</c> is ignored for Checking.</summary>
public sealed record SavingsTransferRequest(
    TransferSourceKind SourceKind, int FromAccountId, int ToAccountId, decimal Amount, string? Memo);
