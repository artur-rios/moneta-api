using ArturRios.Mediator.Command;
using ArturRios.Moneta.Shared.Apps;

namespace ArturRios.Moneta.Command.Output;

/// <summary>The customer the app created (UC-40); the controller answers with it as <c>data</c>.</summary>
public class AppCustomerCommandOutput : CommandOutput
{
    public AppCustomerView Customer { get; init; } = null!;
}
