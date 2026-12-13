using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using ArturRios.Moneta.Infrastructure.Configuration;
using ArturRios.Moneta.Shared.Secrets;

namespace ArturRios.Moneta.Infrastructure.Secrets;

/// <summary>
///     AES-256-GCM under the configured master keys (IR-07). A stored value reads <c>v{version}:{base64}</c>, the
///     base64 holding the 12-byte nonce, the ciphertext and the 16-byte tag. The version label is authenticated too, so
///     a value relabelled to another version does not decrypt.
/// </summary>
public sealed class AesGcmSecretProtector(SecretsSettings settings) : ISecretProtector
{
    private const int NonceLength = 12;
    private const int TagLength = 16;

    public int CurrentVersion => settings.Current.Version;

    public string Protect(string secret)
    {
        var plaintext = Encoding.UTF8.GetBytes(secret);
        var payload = new byte[NonceLength + plaintext.Length + TagLength];
        var nonce = payload.AsSpan(0, NonceLength);
        RandomNumberGenerator.Fill(nonce);

        using var aes = new AesGcm(settings.Current.Key, TagLength);
        aes.Encrypt(nonce, plaintext, payload.AsSpan(NonceLength, plaintext.Length),
            payload.AsSpan(NonceLength + plaintext.Length), Label(settings.Current.Version));

        return $"v{settings.Current.Version.ToString(CultureInfo.InvariantCulture)}:{Convert.ToBase64String(payload)}";
    }

    public string Unprotect(string stored)
    {
        if (!TryParse(stored, out var version, out var payload))
        {
            throw new SecretUnreadableException("it is not a protected value");
        }

        var key = KeyOf(version) ?? throw new SecretUnreadableException(
            $"it was encrypted under key version {version}, which is not configured");

        var ciphertextLength = payload.Length - NonceLength - TagLength;
        var plaintext = new byte[ciphertextLength];

        try
        {
            using var aes = new AesGcm(key.Key, TagLength);
            aes.Decrypt(payload.AsSpan(0, NonceLength), payload.AsSpan(NonceLength, ciphertextLength),
                payload.AsSpan(NonceLength + ciphertextLength), plaintext, Label(version));
        }
        catch (AuthenticationTagMismatchException)
        {
            throw new SecretUnreadableException("it was changed, or encrypted under another key of that version");
        }

        return Encoding.UTF8.GetString(plaintext);
    }

    public bool IsCurrent(string stored) =>
        TryParse(stored, out var version, out _) && version == settings.Current.Version;

    /// <summary>Whether the current key encrypts and decrypts: what the health check of secrets asks.</summary>
    public bool SelfCheck()
    {
        var probe = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));

        try
        {
            return Unprotect(Protect(probe)) == probe;
        }
        catch (Exception exception) when (exception is SecretUnreadableException or CryptographicException)
        {
            return false;
        }
    }

    private SecretKey? KeyOf(int version) =>
        version == settings.Current.Version ? settings.Current
        : version == settings.Previous?.Version ? settings.Previous
        : null;

    private static byte[] Label(int version) => Encoding.ASCII.GetBytes($"moneta-secret-v{version}");

    private static bool TryParse(string stored, out int version, out byte[] payload)
    {
        version = 0;
        payload = [];

        var separator = stored.IndexOf(':');

        if (separator < 2 || stored[0] != 'v'
                          || !int.TryParse(stored.AsSpan(1, separator - 1), NumberStyles.None,
                              CultureInfo.InvariantCulture, out version))
        {
            return false;
        }

        try
        {
            payload = Convert.FromBase64String(stored[(separator + 1)..]);
        }
        catch (FormatException)
        {
            return false;
        }

        return payload.Length >= NonceLength + TagLength;
    }
}
