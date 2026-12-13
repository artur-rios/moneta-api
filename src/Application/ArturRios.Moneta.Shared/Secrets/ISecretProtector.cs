namespace ArturRios.Moneta.Shared.Secrets;

/// <summary>
///     Encrypts the secrets Moneta stores (IR-07): payment credentials, payment-company webhook secrets and integration
///     signing secrets. A stored value carries the version of the key that encrypted it.
/// </summary>
public interface ISecretProtector
{
    /// <summary>The version of the key new values are encrypted under.</summary>
    int CurrentVersion { get; }

    /// <summary>Encrypts <paramref name="secret" /> under the current key, as a value to store.</summary>
    string Protect(string secret);

    /// <summary>Decrypts a stored value under the current or the previous key.</summary>
    /// <exception cref="SecretUnreadableException">
    ///     The value is not one this protector wrote, was changed, or was encrypted under a key no longer configured.
    /// </exception>
    string Unprotect(string stored);

    /// <summary>Whether <paramref name="stored" /> is under the current key, so a rotation can leave it.</summary>
    bool IsCurrent(string stored);
}
