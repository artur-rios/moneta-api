using ArturRios.Data.Relational.Core.Entities;

namespace ArturRios.Moneta.Domain.Entities;

/// <summary>
///     A single-use address that opens a customer session (§4.13, BR-45): made for an app (UC-37) or emailed (UC-38).
///     Only its token's SHA-256 is kept (FR-AU-10, FR-CA-03).
/// </summary>
public class SessionLink : Entity<long>
{
    public long CustomerId { get; init; }

    public Customer Customer { get; init; } = null!;

    public byte[] TokenHash { get; init; } = [];

    /// <summary>The app's address the customer area links back to (FR-CA-07).</summary>
    public string? ReturnUrl { get; init; }

    public DateTimeOffset ExpiresAt { get; init; }

    public DateTimeOffset? UsedAt { get; private set; }

    /// <returns>The link, and its token, which only the link's address carries.</returns>
    public static (SessionLink Link, string Token) Create(Customer customer, string? returnUrl, TimeSpan lifetime,
        DateTimeOffset now)
    {
        var token = InvitationTokens.New();

        return (new SessionLink
        {
            Customer = customer,
            CustomerId = customer.Id,
            TokenHash = InvitationTokens.Hash(token),
            ReturnUrl = returnUrl,
            ExpiresAt = now + lifetime
        }, token);
    }

    /// <summary>FR-CA-03: unused and unexpired.</summary>
    public bool OpensAt(DateTimeOffset now) => UsedAt is null && now < ExpiresAt;

    public void Use(DateTimeOffset now) => UsedAt = now;
}
