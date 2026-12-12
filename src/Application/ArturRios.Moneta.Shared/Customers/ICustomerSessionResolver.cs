namespace ArturRios.Moneta.Shared.Customers;

/// <summary>
///     Finds the customer session a token belongs to (IR-03, FR-AU-10 to FR-AU-12). The customer area's use cases
///     register the resolver, which also ends idle sessions; until one is registered, no session token is accepted.
/// </summary>
public interface ICustomerSessionResolver
{
    /// <returns>The session's customer and seller, or <see langword="null" /> for a token not of an open session.</returns>
    Task<CustomerSessionOwner?> ResolveAsync(string token, CancellationToken cancellationToken);
}

/// <summary>An open customer session, its customer and their seller.</summary>
public sealed record CustomerSessionOwner(Guid SessionId, Guid CustomerId, Guid SellerId);
