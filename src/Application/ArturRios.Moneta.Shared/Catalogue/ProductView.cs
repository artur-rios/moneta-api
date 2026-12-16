using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;

namespace ArturRios.Moneta.Shared.Catalogue;

/// <summary>A price as every member reads it; amounts in whole minor units.</summary>
public sealed record PriceView(
    Guid Id,
    Guid ProductId,
    long? AmountBrl,
    long? AmountUsd,
    PriceInterval? Interval,
    int? TrialDays,
    bool PerSeat,
    DateTimeOffset? UsedAt,
    DateTimeOffset? ArchivedAt)
{
    public static PriceView From(Price price) => new(price.PublicId, price.Product.PublicId, price.AmountBrl,
        price.AmountUsd, price.Interval, price.TrialDays, price.PerSeat, price.UsedAt, price.ArchivedAt);
}

/// <summary>A product as every member reads it, with its prices, archived ones included, oldest first.</summary>
public sealed record ProductView(
    Guid Id,
    string Name,
    string? Description,
    ProductKind Kind,
    DateTimeOffset? ArchivedAt,
    IReadOnlyList<PriceView> Prices)
{
    public static ProductView From(Product product, IEnumerable<Price>? prices = null) =>
        new(product.PublicId, product.Name, product.Description, product.Kind, product.ArchivedAt,
            [.. (prices ?? []).Select(PriceView.From)]);
}
