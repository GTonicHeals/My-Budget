using MyBudget.Data;

namespace MyBudget.Features.Vault.Domain;

/// <summary>
/// A sensitive utility or service account entry. <see cref="AccountNumber"/>, <see cref="ContractNumber"/>
/// and <see cref="Notes"/> are encrypted at rest by a value converter; <see cref="Provider"/> and
/// <see cref="Label"/> stay plaintext so they can be sorted and indexed. Always personal: never shared.
/// </summary>
public class UtilityAccount
{
    public int Id { get; set; }
    public string UserId { get; set; } = default!;

    public string Provider { get; set; } = default!;
    public string Label { get; set; } = default!;

    // Encrypted at rest: ciphertext persisted, plaintext only in memory.
    public string AccountNumber { get; set; } = default!;
    public string? ContractNumber { get; set; }
    public string? Notes { get; set; }

    // Encryption tracking metadata.
    public string EncKeyId { get; set; } = default!;
    public int EncSchemeVersion { get; set; } = 1;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;

    public AppUser User { get; set; } = default!;
}
