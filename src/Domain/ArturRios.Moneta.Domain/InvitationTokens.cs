using System.Security.Cryptography;
using System.Text;

namespace ArturRios.Moneta.Domain;

/// <summary>
///     The single-use tokens in invitation links (FR-PL-03): 32 random bytes in base64url, of which only the SHA-256 is
///     kept, and by which an opened link is looked up.
/// </summary>
public static class InvitationTokens
{
    private const int Bytes = 32;

    /// <summary>The longest token looked up: anything longer was never issued, and is not hashed.</summary>
    private const int MaxLength = 128;

    public static string New() =>
        Convert.ToBase64String(RandomNumberGenerator.GetBytes(Bytes)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    public static byte[] Hash(string token) => SHA256.HashData(Encoding.ASCII.GetBytes(token));

    /// <summary>Whether <paramref name="token" /> could have been issued: base64url, of a bounded length.</summary>
    public static bool IsWellFormed(string? token) =>
        token is { Length: > 0 and <= MaxLength } && token.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');
}
