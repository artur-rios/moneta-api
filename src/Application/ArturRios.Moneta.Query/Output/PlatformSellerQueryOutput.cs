using ArturRios.Mediator.Query;
using ArturRios.Moneta.Domain.Enums;

namespace ArturRios.Moneta.Query.Output;

/// <summary>A seller in the platform admin's list: who it is, its state, creation and team size, nothing inside it.</summary>
public class PlatformSellerQueryOutput : QueryOutput
{
    public Guid Id { get; init; }

    public string Name { get; init; } = string.Empty;

    public string Country { get; init; } = string.Empty;

    public SellerState State { get; init; }

    public DateTimeOffset CreatedAt { get; init; }

    /// <summary>How many members it has.</summary>
    public int Members { get; init; }
}
