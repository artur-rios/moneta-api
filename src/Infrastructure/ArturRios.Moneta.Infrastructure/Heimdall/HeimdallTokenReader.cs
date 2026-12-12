using System.IdentityModel.Tokens.Jwt;
using ArturRios.Jwt;
using ArturRios.Moneta.Infrastructure.Configuration;
using ArturRios.Moneta.Shared.Identity;

namespace ArturRios.Moneta.Infrastructure.Heimdall;

/// <summary>
///     <see cref="IHeimdallTokenReader" /> over the keys <see cref="HeimdallJwks" /> keeps: the signature and the
///     lifetime through <c>ArturRios.Jwt</c>, which checks an EC key's tokens as ES256 only; then the issuer, the
///     audience, that it is a full token naming an identity; then Heimdall's claims for an identity of Moneta's
///     scope: a User of the scope is a member, and the Scope Admin owning it is the platform admin (BR-04).
/// </summary>
/// <remarks>
///     Heimdall's claims are strings: <c>id</c> the identity's public identifier, <c>role</c> its role's number,
///     <c>scopeId</c> a User's scope, <c>ownedScopeIds</c> the scopes a Scope Admin owns, comma-separated, and
///     <c>mfaPending</c> or <c>subjectRightsOnly</c> on the tokens that are not full ones. A genuine full token whose
///     role and scopes are not Moneta's is <see cref="HeimdallTokenTrust.OutsideScope" />: an identity of another
///     scope, which the UI API refuses as unauthenticated.
/// </remarks>
public sealed class HeimdallTokenReader(HeimdallJwks jwks, HeimdallSettings options, JwtHandler handler)
    : IHeimdallTokenReader
{
    private static readonly JwtSecurityTokenHandler s_reader = new();

    public async Task<HeimdallTokenReading> ReadAsync(string token, CancellationToken cancellationToken)
    {
        if (await GenuineAsync(token, cancellationToken) is not { } jwt
            || !jwt.Audiences.Contains(options.TokenAudience, StringComparer.Ordinal)
            || Claim(jwt, "mfaPending") is not null
            || Claim(jwt, "subjectRightsOnly") is not null
            || !Guid.TryParse(Claim(jwt, "id"), out var identityId))
        {
            return HeimdallTokenReading.Untrusted;
        }

        return Claim(jwt, "role") switch
        {
            "3" when Guid.TryParse(Claim(jwt, "scopeId"), out var scopeId) && scopeId == options.ScopeId =>
                HeimdallTokenReading.Trusted(new HeimdallIdentity(identityId, HeimdallRole.Member)),
            "2" when (Claim(jwt, "ownedScopeIds") ?? string.Empty)
                .Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                .Any(owned => Guid.TryParse(owned, out var ownedId) && ownedId == options.ScopeId) =>
                HeimdallTokenReading.Trusted(new HeimdallIdentity(identityId, HeimdallRole.ScopeAdmin)),
            _ => HeimdallTokenReading.OutsideScope
        };
    }


    /// <summary>
    ///     The token, when it names a key Heimdall publishes, its signature and lifetime check out against it, and it
    ///     names the configured issuer; otherwise <see langword="null" />. The audience is the caller's to check.
    /// </summary>
    private async Task<JwtSecurityToken?> GenuineAsync(string token, CancellationToken cancellationToken)
    {
        // Heimdall's tokens name their key; one that does not is not Heimdall's, and costs no fetch.
        if (string.IsNullOrWhiteSpace(token) || handler.GetKeyIdFromToken(token) is not { } keyId)
        {
            return null;
        }

        await jwks.EnsureKnownAsync(keyId, cancellationToken);

        if (!await handler.IsTokenValidAsync(token, jwks.Keys))
        {
            return null;
        }

        var jwt = s_reader.ReadJwtToken(token);

        return jwt.Issuer == options.TokenIssuer ? jwt : null;
    }

    private static string? Claim(JwtSecurityToken jwt, string type) =>
        jwt.Claims.FirstOrDefault(claim => claim.Type == type)?.Value;
}
