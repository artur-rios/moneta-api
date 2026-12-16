using ArturRios.Mediator.Query;

namespace ArturRios.Moneta.Query.Input;

/// <summary><c>GET /api/platform/sellers</c> (FR-PL-10): the sellers, by name.</summary>
public class ListPlatformSellersQuery : BaseQuery
{
    /// <summary>Only those in this state: Active or Suspended (any case).</summary>
    public string? State { get; set; }
}
