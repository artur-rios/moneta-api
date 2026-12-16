namespace ArturRios.Moneta.Shared.Apps;

/// <summary>
///     Finds the integration an API key belongs to (IR-03), by the key's SHA-256: Moneta keeps keys hashed and shows
///     each once. The integrations use case registers the resolver; until one is registered, no key is accepted.
/// </summary>
public interface IApiKeyResolver
{
    /// <param name="keyHash">The key's SHA-256, as upper-case hexadecimal.</param>
    /// <returns>The key's integration and seller, or <see langword="null" /> for a key unknown or revoked.</returns>
    Task<ApiKeyOwner?> ResolveAsync(string keyHash, CancellationToken cancellationToken);
}

/// <summary>An active API key's integration and the seller it belongs to.</summary>
public sealed record ApiKeyOwner(Guid IntegrationId, Guid SellerId);
