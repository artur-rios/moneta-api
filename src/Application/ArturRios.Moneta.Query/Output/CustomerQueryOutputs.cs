using ArturRios.Mediator.Query;
using ArturRios.Moneta.Shared.Apps;
using ArturRios.Moneta.Shared.Customers;

namespace ArturRios.Moneta.Query.Output;

/// <summary>The customers a search found; the controller answers with the list as <c>data</c>.</summary>
public class SellerCustomersQueryOutput : QueryOutput
{
    public IReadOnlyList<SellerCustomerView> Customers { get; init; } = [];
}

/// <summary>A customer's page in the seller area.</summary>
public class SellerCustomerQueryOutput : QueryOutput
{
    public SellerCustomerDetailView Customer { get; init; } = null!;
}

/// <summary>A customer's data, exported.</summary>
public class CustomerExportQueryOutput : QueryOutput
{
    public CustomerExport Export { get; init; } = null!;
}

/// <summary>The customers the app found; the controller answers with the list as <c>data</c>.</summary>
public class AppCustomersQueryOutput : QueryOutput
{
    public IReadOnlyList<AppCustomerView> Customers { get; init; } = [];
}

/// <summary>A customer with their records, for the app.</summary>
public class AppCustomerQueryOutput : QueryOutput
{
    public AppCustomerRecordsView Customer { get; init; } = null!;
}
