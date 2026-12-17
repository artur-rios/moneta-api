using ArturRios.Mediator.Query;

namespace ArturRios.Moneta.Query.Input;

/// <summary><c>GET /api/v1/products</c> (UC-19 step 1, FR-CT-10).</summary>
public class ListAppProductsQuery : BaseQuery
{
    /// <summary>The integration of the request's API key.</summary>
    public Guid IntegrationId { get; set; }
}

/// <summary><c>GET /api/v1/subscriptions/{id}</c> (§5.9, FR-EV-13).</summary>
public class GetAppSubscriptionQuery : BaseQuery
{
    /// <summary>The integration of the request's API key.</summary>
    public Guid IntegrationId { get; set; }

    public Guid SubscriptionId { get; set; }
}

/// <summary><c>GET /api/v1/checkouts/{id}</c> (§5.9, FR-CK-21).</summary>
public class GetAppCheckoutQuery : BaseQuery
{
    /// <summary>The integration of the request's API key.</summary>
    public Guid IntegrationId { get; set; }

    public Guid CheckoutId { get; set; }
}

/// <summary><c>GET /api/checkouts/{id}</c>: the checkout page (UC-20 step 1, FR-CK-06).</summary>
public class GetCheckoutPageQuery : BaseQuery
{
    public Guid CheckoutId { get; set; }
}
