using ArturRios.Mediator.Query;

namespace ArturRios.Moneta.Query.Input;

/// <summary><c>GET /api/customer-area/subscriptions</c> (UC-39 step 1, FR-CA-04).</summary>
public class ListCustomerSubscriptionsQuery : BaseQuery
{
    /// <summary>The customer of the request's session (FR-AU-12).</summary>
    public Guid CustomerId { get; set; }
}

/// <summary><c>GET /api/customer-area/bills</c> (UC-39 step 2, FR-CA-05).</summary>
public class ListCustomerBillsQuery : BaseQuery
{
    /// <summary>The customer of the request's session (FR-AU-12).</summary>
    public Guid CustomerId { get; set; }
}

/// <summary><c>GET /api/customer-area/details</c> (UC-39 step 3).</summary>
public class GetCustomerDetailsQuery : BaseQuery
{
    /// <summary>The customer of the request's session (FR-AU-12).</summary>
    public Guid CustomerId { get; set; }
}

/// <summary><c>GET /api/customer-area/subscriptions/{id}/prices</c> (UC-28 step 1).</summary>
public class ListCustomerChangePricesQuery : BaseQuery
{
    public Guid SubscriptionId { get; set; }

    /// <summary>The customer of the request's session (FR-AU-12).</summary>
    public Guid CustomerId { get; set; }
}
