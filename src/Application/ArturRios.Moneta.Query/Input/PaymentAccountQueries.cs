using ArturRios.Mediator.Query;

namespace ArturRios.Moneta.Query.Input;

/// <summary><c>GET /api/sellers/{sellerId}/payment-accounts</c> (UC-08 AF-07, UC-10 step 1).</summary>
public class ListPaymentAccountsQuery : BaseQuery
{
    public Guid SellerId { get; set; }

    /// <summary>The caller's Heimdall identity, who must be a member of the seller.</summary>
    public Guid IdentityId { get; set; }
}

/// <summary><c>GET /api/payment-companies</c>: the companies Moneta can connect, and what each asks for (UC-08 step 2).</summary>
public class ListPaymentCompaniesQuery : BaseQuery;

/// <summary><c>GET /api/sellers/{sellerId}/payment-orders</c> (UC-09 step 1).</summary>
public class ListPaymentOrdersQuery : BaseQuery
{
    public Guid SellerId { get; set; }

    /// <summary>The caller's Heimdall identity, who must be a member of the seller.</summary>
    public Guid IdentityId { get; set; }
}

/// <summary><c>GET /api/sellers/{sellerId}/products</c> (UC-16 step 1).</summary>
public class ListProductsQuery : BaseQuery
{
    public Guid SellerId { get; set; }

    /// <summary>The caller's Heimdall identity, who must be a member of the seller.</summary>
    public Guid IdentityId { get; set; }
}

/// <summary><c>GET /api/sellers/{sellerId}/coupons</c> (UC-18 step 1).</summary>
public class ListCouponsQuery : BaseQuery
{
    public Guid SellerId { get; set; }

    /// <summary>The caller's Heimdall identity, who must be a member of the seller.</summary>
    public Guid IdentityId { get; set; }
}

/// <summary><c>GET /api/sellers/{sellerId}/integrations</c> (UC-13 step 1).</summary>
public class ListIntegrationsQuery : BaseQuery
{
    public Guid SellerId { get; set; }

    /// <summary>The caller's Heimdall identity, who must be a member of the seller.</summary>
    public Guid IdentityId { get; set; }
}

/// <summary><c>GET /api/sellers/{sellerId}/integrations/{id}/deliveries</c> (UC-15 step 6).</summary>
public class ListDeliveriesQuery : BaseQuery
{
    public Guid SellerId { get; set; }

    public Guid IntegrationId { get; set; }

    /// <summary>The caller's Heimdall identity, who must be a member of the seller.</summary>
    public Guid IdentityId { get; set; }
}
