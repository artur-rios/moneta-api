using ArturRios.Mediator.Query;
using ArturRios.Moneta.Shared.Customers;

namespace ArturRios.Moneta.Query.Output;

/// <summary>The customer's subscriptions; the controller answers with the list as <c>data</c>.</summary>
public class CustomerSubscriptionsQueryOutput : QueryOutput
{
    public IReadOnlyList<CustomerSubscriptionView> Subscriptions { get; init; } = [];
}

/// <summary>The customer's bills; the controller answers with the list as <c>data</c>.</summary>
public class CustomerBillsQueryOutput : QueryOutput
{
    public IReadOnlyList<CustomerBillView> Bills { get; init; } = [];
}

/// <summary>The customer's billing details.</summary>
public class CustomerDetailsQueryOutput : QueryOutput
{
    public CustomerDetailsView? Details { get; init; }
}

/// <summary>The prices a subscription may move to (UC-28 step 1).</summary>
public class CustomerChangePricesQueryOutput : QueryOutput
{
    public IReadOnlyList<CustomerPriceOption> Prices { get; init; } = [];
}

/// <summary>A customer's receipt (UC-36 step 2).</summary>
public class CustomerReceiptQueryOutput : QueryOutput
{
    public CustomerReceiptView Receipt { get; init; } = null!;
}

/// <summary>An overdue bill's page (UC-30 step 2).</summary>
public class BillPageQueryOutput : QueryOutput
{
    public BillPageView Bill { get; init; } = null!;
}

/// <summary>The customer's saved methods; the controller answers with the list as <c>data</c>.</summary>
public class CustomerMethodsQueryOutput : QueryOutput
{
    public IReadOnlyList<CustomerMethodView> Methods { get; init; } = [];
}
