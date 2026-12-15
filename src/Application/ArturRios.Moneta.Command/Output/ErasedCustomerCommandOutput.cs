using ArturRios.Mediator.Command;
using ArturRios.Moneta.Shared.Customers;

namespace ArturRios.Moneta.Command.Output;

/// <summary>The customer, their personal data erased (UC-41).</summary>
public class ErasedCustomerCommandOutput : CommandOutput
{
    public SellerCustomerView Customer { get; init; } = null!;
}
