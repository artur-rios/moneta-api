using ArturRios.Mediator.Query;

namespace ArturRios.Moneta.Query.Input;

/// <summary><c>GET /api/me/sellers</c> (FR-AU-04): the sellers the signed-in person is a member of.</summary>
public class ListMySellersQuery : BaseQuery
{
    public Guid IdentityId { get; set; }
}
