using ArturRios.Mediator.Query;
using ArturRios.Moneta.Shared.Disputes;

namespace ArturRios.Moneta.Query.Output;

public class DisputesQueryOutput : QueryOutput
{
    public IReadOnlyList<SellerDisputeView> Disputes { get; init; } = [];

    public bool More { get; init; }
}
