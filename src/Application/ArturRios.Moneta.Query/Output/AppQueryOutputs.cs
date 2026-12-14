using ArturRios.Mediator.Query;
using ArturRios.Moneta.Shared.Apps;

namespace ArturRios.Moneta.Query.Output;

/// <summary>The seller's catalogue for its apps; the controller answers with the list as <c>data</c>.</summary>
public class AppProductsQueryOutput : QueryOutput
{
    public IReadOnlyList<AppProductView> Products { get; init; } = [];
}
