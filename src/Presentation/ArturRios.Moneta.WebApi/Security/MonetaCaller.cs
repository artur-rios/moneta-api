using ArturRios.Util.WebApi.Security.Interfaces;

namespace ArturRios.Moneta.WebApi.Security;

/// <summary>Who a request comes from; its number is the caller's <c>RoleId</c>.</summary>
public enum CallerKind
{
    /// <summary>A member of one or more sellers, by Heimdall's token.</summary>
    Member = 1,

    /// <summary>The platform admin: the Scope Admin owning Moneta's scope in Heimdall (BR-04).</summary>
    PlatformAdmin = 2,

    /// <summary>A customer of one seller, in a customer session.</summary>
    Customer = 3,

    /// <summary>A seller's app, by an API key of one of its integrations.</summary>
    App = 4
}

/// <summary>
///     The authenticated caller, as the validators attach it to the request.
/// </summary>
/// <param name="Id">Heimdall's identity for a member or the platform admin, the session for a customer, the integration for an app.</param>
/// <param name="Kind">Who it is.</param>
/// <param name="SellerId">The seller an app or a customer session belongs to; a member's seller is chosen per request.</param>
/// <param name="CustomerId">A customer session's customer.</param>
public sealed record MonetaCaller(Guid Id, CallerKind Kind, Guid? SellerId = null, Guid? CustomerId = null)
    : IAuthenticatedUser
{
    public int RoleId => (int)Kind;
}
