using System.Security.Cryptography;

namespace MyBudget.Security;

/// <summary>
/// Encrypts and decrypts individual sensitive field values before they are persisted to (and after
/// they are read from) the database. Implementations must behave the same for the same key ring, so
/// the value converters wired into <c>OnModelCreating</c> stay valid across the cached EF model.
/// </summary>
public interface IFieldProtector
{
    /// <summary>
    /// Sentinel returned by <see cref="UnprotectOrSentinel"/> for a field whose ciphertext can't be
    /// decrypted, for example because it was encrypted under a Data Protection key that has since been
    /// lost. Real plaintext can never collide with it, so callers can detect a locked field.
    /// </summary>
    const string Unreadable = " __FIELD_UNREADABLE__ ";

    /// <summary>Identifier of the key or scheme that produced a ciphertext (tracked per row).</summary>
    string KeyId { get; }

    /// <summary>Encrypts plaintext into a storable text payload.</summary>
    string Protect(string plaintext);

    /// <summary>Reverses <see cref="Protect"/>.</summary>
    string Unprotect(string ciphertext);

    /// <summary>
    /// Decrypts like <see cref="Unprotect"/> but never throws: a field whose key is gone returns
    /// <see cref="Unreadable"/>. One locked row therefore can't fail a whole query; the entry is
    /// surfaced as locked instead.
    /// </summary>
    string UnprotectOrSentinel(string ciphertext)
    {
        try { return Unprotect(ciphertext); }
        catch (CryptographicException) { return Unreadable; }
    }
}
