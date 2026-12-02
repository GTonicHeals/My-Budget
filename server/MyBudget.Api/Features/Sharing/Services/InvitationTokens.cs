using System.Security.Cryptography;

namespace MyBudget.Features.Sharing.Services;

/// <summary>
/// Token generation and hashing for invitation links. A token is 256 bits of CSPRNG entropy emitted as
/// URL-safe base64; only the SHA-256 hash of the raw <em>bytes</em> is persisted, so a database dump
/// cannot be replayed against the accept endpoint, and base64 padding/case variations cannot be used to
/// collide a stored hash.
/// </summary>
internal static class InvitationTokens
{
    private const int TokenByteLength = 32; // 256-bit secret, 43 base64url chars on the wire.

    /// <summary>Creates a fresh (rawToken, hash) pair: store the hash, mail the raw token.</summary>
    public static (string RawToken, string Hash) Generate()
    {
        var bytes = RandomNumberGenerator.GetBytes(TokenByteLength);
        return (Base64UrlEncode(bytes), HashBytes(bytes));
    }

    /// <summary>Hashes a raw (URL-decoded base64url) token for comparison against stored hashes.</summary>
    public static string Hash(string rawToken) => HashBytes(Base64UrlDecode(rawToken));

    private static string HashBytes(byte[] bytes) => Convert.ToBase64String(SHA256.HashData(bytes));

    private static string Base64UrlEncode(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static byte[] Base64UrlDecode(string s)
    {
        var normalised = s.Replace('-', '+').Replace('_', '/');
        switch (normalised.Length % 4)
        {
            case 2: normalised += "=="; break;
            case 3: normalised += "="; break;
        }
        try { return Convert.FromBase64String(normalised); }
        catch (FormatException) { return []; } // empty bytes -> hash won't match any stored row
    }
}
