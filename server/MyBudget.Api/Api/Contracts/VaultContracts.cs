namespace MyBudget.Api;

// Wire contract for the account-number vault; must match VaultEntry and VaultInput in src/api/types.ts.

/// <summary>One vault entry. A locked entry (its ciphertext can't be decrypted) has blank secret fields.</summary>
public sealed record VaultEntryResponse(
    int Id, string Provider, string Label, string AccountNumber, string? ContractNumber, string? Notes,
    DateTimeOffset UpdatedAt, bool Locked);

public sealed record SaveVaultEntryRequest(
    string? Provider, string? Label, string? AccountNumber, string? ContractNumber, string? Notes);
