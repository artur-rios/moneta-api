using ArturRios.Mediator.Query;

namespace ArturRios.Moneta.Query.Input;

/// <summary><c>GET /api/v1/products</c> (UC-19 step 1, FR-CT-10).</summary>
public class ListAppProductsQuery : BaseQuery
{
    /// <summary>The integration of the request's API key.</summary>
    public Guid IntegrationId { get; set; }
}
