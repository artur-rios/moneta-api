using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;

namespace ArturRios.Moneta.Shared.Catalogue;

/// <summary>A product as every member reads it.</summary>
public sealed record ProductView(Guid Id, string Name, string? Description, ProductKind Kind, DateTimeOffset? ArchivedAt)
{
    public static ProductView From(Product product) =>
        new(product.PublicId, product.Name, product.Description, product.Kind, product.ArchivedAt);
}
