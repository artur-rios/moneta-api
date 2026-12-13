using ArturRios.Mediator.Query;

namespace ArturRios.Moneta.Query.Input;

/// <summary><c>GET /api/sellers/{sellerId}/settings</c> (UC-07 step 1).</summary>
public class GetSellerSettingsQuery : BaseQuery
{
    public Guid SellerId { get; set; }

    /// <summary>The caller's Heimdall identity, who must be a member of the seller.</summary>
    public Guid IdentityId { get; set; }
}
