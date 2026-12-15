using ArturRios.Mediator.Query;

namespace ArturRios.Moneta.Query.Input;

/// <summary><c>GET /api/sellers/{sellerId}/customers?search=…</c> (UC-40 steps 1 and 2, FR-CU-04).</summary>
public class SearchSellerCustomersQuery : BaseQuery
{
    public Guid SellerId { get; set; }

    public Guid IdentityId { get; set; }

    /// <summary>Part of an email, a name or a reference, ignoring case; none lists the newest customers.</summary>
    public string? Search { get; set; }
}

/// <summary><c>GET /api/sellers/{sellerId}/customers/{id}</c> (UC-40 step 3).</summary>
public class GetSellerCustomerQuery : BaseQuery
{
    public Guid SellerId { get; set; }

    public Guid IdentityId { get; set; }

    public Guid CustomerId { get; set; }
}

/// <summary><c>GET /api/sellers/{sellerId}/customers/{id}/export</c> (UC-40 step 4, FR-CU-05).</summary>
public class ExportSellerCustomerQuery : BaseQuery
{
    public Guid SellerId { get; set; }

    public Guid IdentityId { get; set; }

    public Guid CustomerId { get; set; }
}

/// <summary><c>GET /api/v1/customers?email=…</c> or <c>?reference=…</c> (UC-40, App API step 3).</summary>
public class FindAppCustomersQuery : BaseQuery
{
    /// <summary>The integration of the request's API key.</summary>
    public Guid IntegrationId { get; set; }

    /// <summary>Matched ignoring case.</summary>
    public string? Email { get; set; }

    /// <summary>Matched exactly.</summary>
    public string? Reference { get; set; }
}

/// <summary><c>GET /api/v1/customers/{id}</c> (UC-40, App API step 3).</summary>
public class GetAppCustomerQuery : BaseQuery
{
    /// <summary>The integration of the request's API key.</summary>
    public Guid IntegrationId { get; set; }

    public Guid CustomerId { get; set; }
}
