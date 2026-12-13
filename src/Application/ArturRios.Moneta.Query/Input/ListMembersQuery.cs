using ArturRios.Mediator.Query;

namespace ArturRios.Moneta.Query.Input;

/// <summary><c>GET /api/sellers/{sellerId}/members</c> (FR-MB-03): the seller's members and open member invitations.</summary>
public class ListMembersQuery : BaseQuery
{
    public Guid SellerId { get; set; }

    /// <summary>The caller's Heimdall identity, who must be a member of the seller.</summary>
    public Guid IdentityId { get; set; }
}
