using ArturRios.Mediator.Command;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;

namespace ArturRios.Moneta.Command.Output;

/// <summary>A seller as the platform admin sees it: who it is and its state, nothing inside it (FR-PL-10).</summary>
public class PlatformSellerCommandOutput : CommandOutput
{
    public Guid Id { get; init; }
    public string Name { get; init; } = string.Empty;
    public string Country { get; init; } = string.Empty;
    public SellerState State { get; init; }
    public DateTimeOffset CreatedAt { get; init; }

    public static PlatformSellerCommandOutput From(Seller seller) => new()
    {
        Id = seller.PublicId,
        Name = seller.Name,
        Country = seller.Country,
        State = seller.State,
        CreatedAt = seller.CreatedAt
    };
}
