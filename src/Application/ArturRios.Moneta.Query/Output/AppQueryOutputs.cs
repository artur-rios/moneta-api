using ArturRios.Mediator.Query;
using ArturRios.Moneta.Shared.Apps;
using ArturRios.Moneta.Shared.Checkouts;

namespace ArturRios.Moneta.Query.Output;

/// <summary>The seller's catalogue for its apps; the controller answers with the list as <c>data</c>.</summary>
public class AppProductsQueryOutput : QueryOutput
{
    public IReadOnlyList<AppProductView> Products { get; init; } = [];
}

/// <summary>What the checkout page shows.</summary>
public class CheckoutPageQueryOutput : QueryOutput
{
    public CheckoutPageView Checkout { get; init; } = null!;
}
