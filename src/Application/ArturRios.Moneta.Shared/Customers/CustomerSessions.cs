using ArturRios.Moneta.Domain.Entities;

namespace ArturRios.Moneta.Shared.Customers;

/// <summary>How long a session link works (FR-AU-10) and how long a session lasts without a request (FR-AU-11).</summary>
public sealed record CustomerSessionLimits(TimeSpan LinkLifetime, TimeSpan IdleTimeout);

/// <summary>Opens customer sessions from session links (FR-CA-03, FR-AU-10).</summary>
public interface ICustomerSessions
{
    /// <summary>
    ///     Uses <paramref name="link" /> and opens its customer's session, both or neither: a link used meanwhile by another
    ///     request opens nothing, so a link works once.
    /// </summary>
    /// <returns>The session's token, or <see langword="null" /> when the link was no longer usable.</returns>
    Task<string?> OpenAsync(SessionLink link, DateTimeOffset now, CancellationToken cancellationToken);
}

/// <summary>An opened session, what the customer area starts from (UC-37 step 4).</summary>
/// <param name="Token">The session token, sent as a bearer token on the customer area's requests.</param>
/// <param name="ReturnUrl">The app's address to link back to (FR-CA-07), when the link gave one.</param>
public sealed record CustomerSessionView(
    string Token,
    Guid CustomerId,
    string? CustomerName,
    string? CustomerEmail,
    Guid SellerId,
    string SellerName,
    string? ReturnUrl);
