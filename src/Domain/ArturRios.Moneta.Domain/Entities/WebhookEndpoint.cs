using System.Security.Cryptography;

namespace ArturRios.Moneta.Domain.Entities;

/// <summary>
///     Where an integration receives Moneta's events (System Requirements Document §4.6, UC-14): an <c>https</c> address
///     and the signing secret, stored encrypted under a master key version (IR-07).
/// </summary>
public class WebhookEndpoint
{
    /// <summary>Standard Webhooks' prefix for a symmetric signing secret.</summary>
    public const string SecretStart = "whsec_";

    public const int UrlMaxLength = 2000;

    public long IntegrationId { get; init; }

    public Integration Integration { get; init; } = null!;

    public string Url { get; internal set; } = string.Empty;

    /// <summary>The signing secret as the secret protector stored it: never the secret itself.</summary>
    public string Secret { get; private set; } = string.Empty;

    public int KeyVersion { get; private set; }

    /// <summary>When the current secret was generated (FR-EV-02, FR-EV-03).</summary>
    public DateTimeOffset SecretSetAt { get; internal set; }

    /// <summary>A new signing secret: <c>whsec_</c> and 32 random bytes in base64 (FR-EV-02).</summary>
    public static string NewSecret() => SecretStart + Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));

    /// <summary>An absolute <c>https</c> address, with a host, of at most 2000 characters (FR-EV-01).</summary>
    public static bool IsValidUrl(string? url)
    {
        var trimmed = url?.Trim() ?? string.Empty;

        return trimmed.Length <= UrlMaxLength
               && Uri.TryCreate(trimmed, UriKind.Absolute, out var uri)
               && uri.Scheme == Uri.UriSchemeHttps
               && !string.IsNullOrEmpty(uri.Host);
    }

    /// <summary>Keeps <paramref name="stored" />, encrypted under <paramref name="keyVersion" />, as the secret.</summary>
    public void StoreSecret(string stored, int keyVersion)
    {
        Secret = stored;
        KeyVersion = keyVersion;
    }
}
