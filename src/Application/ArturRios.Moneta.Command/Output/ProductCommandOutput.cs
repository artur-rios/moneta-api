using ArturRios.Mediator.Command;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Shared.Catalogue;

namespace ArturRios.Moneta.Command.Output;

/// <summary>A product as created, changed or archived.</summary>
public class ProductCommandOutput : CommandOutput
{
    public Guid Id { get; init; }
    public string Name { get; init; } = string.Empty;
    public string? Description { get; init; }
    public ProductKind Kind { get; init; }
    public DateTimeOffset? ArchivedAt { get; init; }

    public static ProductCommandOutput From(ProductView view) => new()
    {
        Id = view.Id,
        Name = view.Name,
        Description = view.Description,
        Kind = view.Kind,
        ArchivedAt = view.ArchivedAt
    };
}
