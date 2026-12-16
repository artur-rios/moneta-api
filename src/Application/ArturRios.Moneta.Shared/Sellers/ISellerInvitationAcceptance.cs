using ArturRios.Moneta.Domain.Entities;

namespace ArturRios.Moneta.Shared.Sellers;

/// <summary>
///     Accepting a seller invitation as one write (FR-PL-06, FR-PL-07, UC-02 AF-06): the invitation is marked used only
///     if it is still open, and the seller and its first Owner are created only when it was.
/// </summary>
public interface ISellerInvitationAcceptance
{
    /// <summary>
    ///     Marks <paramref name="invitation" /> used and saves <paramref name="seller" /> with its members, or does nothing
    ///     and answers false when another request used, revoked or outlived it first.
    /// </summary>
    Task<bool> TryAcceptAsync(SellerInvitation invitation, Seller seller, DateTimeOffset now,
        CancellationToken cancellationToken);
}
