using ArturRios.Mediator.Command;
using ArturRios.Moneta.Shared.Apps;

namespace ArturRios.Moneta.Command.Output;

/// <summary>UC-34: the refund, Succeeded or still Pending.</summary>
public class RefundCommandOutput : CommandOutput
{
    public AppRefundView Refund { get; init; } = null!;
}
