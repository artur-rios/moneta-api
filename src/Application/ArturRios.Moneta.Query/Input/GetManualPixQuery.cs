using ArturRios.Mediator.Query;

namespace ArturRios.Moneta.Query.Input;

/// <summary><c>GET /api/sellers/{sellerId}/manual-pix</c> (UC-11 step 1).</summary>
public class GetManualPixQuery : BaseQuery
{
    public Guid SellerId { get; set; }

    /// <summary>The caller's Heimdall identity, who must be a member of the seller.</summary>
    public Guid IdentityId { get; set; }
}
