using System.Security.Cryptography;
using System.Text;
using ArturRios.Data.Relational.Core.Entities;

namespace ArturRios.Moneta.Domain.Entities;

/// <summary>
///     An API key of an integration (System Requirements Document §4.6, BR-47): shown in full once, kept only as its
///     SHA-256 and a short prefix to recognize it (FR-IN-03), refused once revoked (FR-IN-05).
/// </summary>
public class ApiKey : Entity<long>
{
    /// <summary>Every key starts so, which tells it apart from Moneta's other secrets in an app's settings.</summary>
    public const string KeyStart = "mk_";

    /// <summary>The characters kept and shown to recognize a key: its start and the first nine random ones.</summary>
    public const int PrefixLength = 12;

    public Guid PublicId { get; init; } = Guid.NewGuid();

    public long IntegrationId { get; init; }

    public Integration Integration { get; init; } = null!;

    public string Prefix { get; init; } = string.Empty;

    /// <summary>SHA-256 of the key's UTF-8 bytes.</summary>
    public byte[] Hash { get; init; } = [];

    public DateTimeOffset CreatedAt { get; init; }

    /// <summary>When an app last called with it (FR-IN-07).</summary>
    public DateTimeOffset? LastUsedAt { get; set; }

    public DateTimeOffset? RevokedAt { get; private set; }

    public bool IsActive => RevokedAt is null;

    public static byte[] HashOf(string key) => SHA256.HashData(Encoding.UTF8.GetBytes(key));

    /// <summary>A new key: <see cref="KeyStart" /> and 32 random bytes in base64url.</summary>
    internal static (ApiKey Key, string Secret) Issue(Integration integration, DateTimeOffset now)
    {
        var secret = KeyStart + InvitationTokens.New();

        return (new ApiKey
        {
            Integration = integration,
            Prefix = secret[..PrefixLength],
            Hash = HashOf(secret),
            CreatedAt = now
        }, secret);
    }

    /// <summary>False, and nothing changes, when it is revoked already.</summary>
    internal bool Revoke(DateTimeOffset now)
    {
        if (!IsActive)
        {
            return false;
        }

        RevokedAt = now;

        return true;
    }
}
