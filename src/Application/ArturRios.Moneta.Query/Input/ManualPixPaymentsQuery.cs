using ArturRios.Mediator.Query;

namespace ArturRios.Moneta.Query.Input;

/// <summary><c>GET /api/sellers/{sellerId}/manual-pix-payments</c> (UC-24 step 6).</summary>
public class ManualPixPaymentsQuery : BaseQuery
{
    public Guid SellerId { get; set; }

    /// <summary>The caller's Heimdall identity, who must be a member of the seller.</summary>
    public Guid IdentityId { get; set; }
}
