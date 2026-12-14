using ArturRios.Mediator.Command;
using ArturRios.Moneta.Shared.Apps;

namespace ArturRios.Moneta.Command.Output;

/// <summary>The checkout an App API command acted on; the controller answers with it as <c>data</c>.</summary>
public class CheckoutCommandOutput : CommandOutput
{
    public AppCheckoutView? Checkout { get; init; }
}
