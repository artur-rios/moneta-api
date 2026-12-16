using ArturRios.Mediator.Query;

namespace ArturRios.Moneta.Query.Input;

/// <summary><c>GET /api/sellers/{sellerId}/disputes</c> (UC-35 step 5).</summary>
public class DisputesQuery : BaseQuery
{
    public Guid SellerId { get; set; }

    public Guid IdentityId { get; set; }
}
