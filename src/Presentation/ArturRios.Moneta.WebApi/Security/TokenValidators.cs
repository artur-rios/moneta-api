using System.Security.Cryptography;
using System.Text;
using ArturRios.Moneta.Shared.Apps;
using ArturRios.Moneta.Shared.Customers;
using ArturRios.Moneta.Shared.Identity;
using ArturRios.Util.WebApi.Security.Interfaces;
using ArturRios.Util.WebApi.Security.Records;

namespace ArturRios.Moneta.WebApi.Security;

/// <summary>
///     The UI API's Heimdall tokens (IR-03): a member of Moneta's scope, or the Scope Admin owning it, who is the
///     platform admin. Refused on every other surface, so a member's token never opens the App API.
/// </summary>
public sealed class HeimdallTokenValidator(IHeimdallTokenReader reader) : ITokenValidator
{
    public async Task<TokenValidationResult> ValidateAsync(string token, HttpContext context)
    {
        if (ApiSurfaces.Of(context.Request.Path) != ApiSurface.UiApi)
        {
            return TokenValidators.Refused;
        }

        var reading = await reader.ReadAsync(token, context.RequestAborted);

        return reading is { Trust: HeimdallTokenTrust.Trusted, Identity: { } identity }
            ? new TokenValidationResult(new MonetaCaller(identity.IdentityId,
                identity.Role == HeimdallRole.ScopeAdmin ? CallerKind.PlatformAdmin : CallerKind.Member), null)
            : TokenValidators.Refused;
    }
}

/// <summary>
///     The App API's API keys (IR-03), matched by their SHA-256 through every registered <see cref="IApiKeyResolver" />.
///     Refused on every other surface.
/// </summary>
public sealed class ApiKeyValidator : ITokenValidator
{
    public async Task<TokenValidationResult> ValidateAsync(string token, HttpContext context)
    {
        if (ApiSurfaces.Of(context.Request.Path) != ApiSurface.AppApi || string.IsNullOrEmpty(token))
        {
            return TokenValidators.Refused;
        }

        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

        foreach (var resolver in context.RequestServices.GetServices<IApiKeyResolver>())
        {
            if (await resolver.ResolveAsync(hash, context.RequestAborted) is { } owner)
            {
                return new TokenValidationResult(new MonetaCaller(owner.IntegrationId, CallerKind.App, owner.SellerId), null);
            }
        }

        return TokenValidators.Refused;
    }
}

/// <summary>
///     The UI API's customer session tokens (IR-03), through every registered <see cref="ICustomerSessionResolver" />.
///     Refused on every other surface.
/// </summary>
public sealed class CustomerSessionValidator : ITokenValidator
{
    public async Task<TokenValidationResult> ValidateAsync(string token, HttpContext context)
    {
        if (ApiSurfaces.Of(context.Request.Path) != ApiSurface.UiApi || string.IsNullOrEmpty(token))
        {
            return TokenValidators.Refused;
        }

        foreach (var resolver in context.RequestServices.GetServices<ICustomerSessionResolver>())
        {
            if (await resolver.ResolveAsync(token, context.RequestAborted) is { } session)
            {
                return new TokenValidationResult(
                    new MonetaCaller(session.SessionId, CallerKind.Customer, session.SellerId, session.CustomerId), null);
            }
        }

        return TokenValidators.Refused;
    }
}

internal static class TokenValidators
{
    /// <summary>The one refusal every validator gives: which one refused, and why, is not the caller's to learn.</summary>
    public static readonly TokenValidationResult Refused = new(null, "The token is not valid here.");
}
