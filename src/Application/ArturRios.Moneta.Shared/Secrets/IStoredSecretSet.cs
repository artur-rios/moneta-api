namespace ArturRios.Moneta.Shared.Secrets;

/// <summary>
///     A kind of stored secret (a seller's payment credentials, an app's signing secret, …), which
///     <c>--rotate-secrets</c> re-encrypts under the current key (IR-08). Each use case that stores a secret registers
///     one.
/// </summary>
public interface IStoredSecretSet
{
    /// <summary>
    ///     Re-encrypts every value of this set not under <paramref name="protector" />'s current key, and counts those
    ///     re-encrypted and those it could not read.
    /// </summary>
    Task<SecretRotationReport> RotateAsync(ISecretProtector protector, CancellationToken cancellationToken);
}

/// <summary>
///     What a rotation did: how many values it re-encrypted, and how many remain under an older version because they
///     could not be read with the configured keys.
/// </summary>
public sealed record SecretRotationReport(int ReEncrypted, int Remaining)
{
    public static SecretRotationReport operator +(SecretRotationReport left, SecretRotationReport right) =>
        new(left.ReEncrypted + right.ReEncrypted, left.Remaining + right.Remaining);
}
