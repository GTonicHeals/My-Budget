using System.Text;
using MyBudget.Security;

namespace MyBudget.Tests.Infrastructure;

/// <summary>
/// Deterministic, reversible stand-in for the Data Protection field protector. The "enc:" prefix plus
/// base64 lets tests assert both that a value at rest is not plaintext and that it round-trips.
/// </summary>
public sealed class FakeFieldProtector : IFieldProtector
{
    public string KeyId => "test";

    public string Protect(string plaintext)
        => "enc:" + Convert.ToBase64String(Encoding.UTF8.GetBytes(plaintext));

    public string Unprotect(string ciphertext)
        => Encoding.UTF8.GetString(Convert.FromBase64String(ciphertext["enc:".Length..]));
}
