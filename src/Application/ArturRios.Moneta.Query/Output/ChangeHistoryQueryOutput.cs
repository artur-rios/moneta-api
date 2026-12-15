using ArturRios.Mediator.Query;
using ArturRios.Moneta.Shared.History;

namespace ArturRios.Moneta.Query.Output;

public class ChangeHistoryQueryOutput : QueryOutput
{
    public IReadOnlyList<ChangeHistoryEntry> Entries { get; init; } = [];

    public bool More { get; init; }
}
