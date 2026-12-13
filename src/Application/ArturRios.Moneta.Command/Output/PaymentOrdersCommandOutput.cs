using ArturRios.Mediator.Command;
using ArturRios.Moneta.Shared.Payments;

namespace ArturRios.Moneta.Command.Output;

/// <summary>Every payment order, as saved.</summary>
public class PaymentOrdersCommandOutput : CommandOutput
{
    public IReadOnlyList<PaymentOrderView> Orders { get; init; } = [];
}
