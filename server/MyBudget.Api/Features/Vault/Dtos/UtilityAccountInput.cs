namespace MyBudget.Features.Vault.Dtos;

/// <summary>Input for creating or updating a vault entry. The sensitive fields are plaintext here and
/// only become ciphertext when the entity is persisted (via the EF value converter).</summary>
public sealed record UtilityAccountInput(
    string Provider,
    string Label,
    string AccountNumber,
    string? ContractNumber = null,
    string? Notes = null);
