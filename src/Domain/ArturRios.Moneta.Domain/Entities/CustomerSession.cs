using ArturRios.Data.Relational.Core.Entities;

namespace ArturRios.Moneta.Domain.Entities;

/// <summary>
///     A customer's session in the customer area (§4.13): opened by a session link, limited to that customer's records
///     (FR-AU-12), and ended after a time without a request or by signing out (FR-AU-11). Only its token's hash is kept.
/// </summary>
public class CustomerSession : Entity<long>
{
    /// <summary>The identifier the session token names, and the caller's identifier in the API.</summary>
    public Guid PublicId { get; init; }

    public long CustomerId { get; init; }

    public Customer Customer { get; init; } = null!;

    public byte[] TokenHash { get; init; } = [];

    public DateTimeOffset LastSeenAt { get; private set; }

    public DateTimeOffset? EndedAt { get; private set; }

    public static CustomerSession Open(Customer customer, Guid publicId, byte[] tokenHash, DateTimeOffset now) => new()
    {
        Customer = customer,
        CustomerId = customer.Id,
        PublicId = publicId,
        TokenHash = tokenHash,
        LastSeenAt = now
    };

    /// <summary>FR-AU-11: not ended, and seen within <paramref name="idleTimeout" />.</summary>
    public bool IsOpenAt(DateTimeOffset now, TimeSpan idleTimeout) => EndedAt is null && now < LastSeenAt + idleTimeout;

    public void End(DateTimeOffset now) => EndedAt = now;
}
