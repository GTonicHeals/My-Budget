using Microsoft.AspNetCore.DataProtection;

namespace MyBudget.Security;

/// <summary>
/// Field protector backed by the ASP.NET Core Data Protection API. Derived from the singleton
/// <see cref="IDataProtectionProvider"/>, so every instance behaves identically, which is why it is
/// safe to capture in EF value converters even though the EF model is cached.
/// </summary>
public sealed class DataProtectionFieldProtector : IFieldProtector
{
    /// <summary>The Data Protection purpose string; changing it makes existing ciphertext unreadable.</summary>
    public const string Purpose = "MyBudget.Vault.Fields.v1";

    private readonly IDataProtector _protector;

    public DataProtectionFieldProtector(IDataProtectionProvider provider)
        => _protector = provider.CreateProtector(Purpose);

    public string KeyId => "vault.v1";

    public string Protect(string plaintext) => _protector.Protect(plaintext);

    public string Unprotect(string ciphertext) => _protector.Unprotect(ciphertext);
}
