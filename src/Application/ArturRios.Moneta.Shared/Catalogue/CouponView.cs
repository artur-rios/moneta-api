using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;

namespace ArturRios.Moneta.Shared.Catalogue;

/// <summary>A coupon as every member reads it; <see cref="Products" /> empty means every product.</summary>
public sealed record CouponView(
    Guid Id,
    string Code,
    decimal? PercentOff,
    long? AmountOff,
    string? Currency,
    CouponDuration Duration,
    int? DurationPeriods,
    DateTimeOffset? ExpiresAt,
    int? MaxUses,
    int Uses,
    DateTimeOffset? ArchivedAt,
    IReadOnlyList<Guid> Products)
{
    public static CouponView From(Coupon coupon) => new(coupon.PublicId, coupon.Code, coupon.PercentOff,
        coupon.AmountOff, coupon.Currency, coupon.Duration, coupon.DurationPeriods, coupon.ExpiresAt, coupon.MaxUses,
        coupon.Uses, coupon.ArchivedAt, [.. coupon.Products.Select(product => product.PublicId)]);
}
