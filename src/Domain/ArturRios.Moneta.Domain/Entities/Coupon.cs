using System.Text.Json;
using ArturRios.Data.Relational.Core.Entities;
using ArturRios.Moneta.Domain.Enums;

namespace ArturRios.Moneta.Domain.Entities;

/// <summary>
///     What a coupon takes off (FR-CP-01): a percentage, or a fixed amount in minor units of one currency; for how
///     long; and its optional expiry and limit of uses.
/// </summary>
public sealed record CouponTerms(
    string Code,
    decimal? PercentOff,
    long? AmountOff,
    string? Currency,
    CouponDuration Duration,
    int? DurationPeriods,
    DateTimeOffset? ExpiresAt,
    int? MaxUses);

/// <summary>
///     A seller's coupon (System Requirements Document §4.7), under a code unique in the seller ignoring case
///     (FR-CP-02). It is never changed; archived, it cannot be applied anew and subscriptions keep it (FR-CP-03).
/// </summary>
public class Coupon : Entity<long>
{
    public const int CodeMaxLength = 50;

    private static readonly JsonSerializerOptions s_json = new(JsonSerializerDefaults.Web);

    public Guid PublicId { get; init; } = Guid.NewGuid();

    public long SellerId { get; init; }

    public Seller Seller { get; init; } = null!;

    /// <summary>As the seller wrote it.</summary>
    public string Code { get; init; } = string.Empty;

    /// <summary>The code upper-cased: unique in the seller.</summary>
    public string NormalizedCode { get; init; } = string.Empty;

    public decimal? PercentOff { get; init; }

    /// <summary>In minor units of <see cref="Currency" />.</summary>
    public long? AmountOff { get; init; }

    public string? Currency { get; init; }

    public CouponDuration Duration { get; init; }

    /// <summary>For a <see cref="CouponDuration.Repeating" /> coupon.</summary>
    public int? DurationPeriods { get; init; }

    /// <summary>After it, no new use.</summary>
    public DateTimeOffset? ExpiresAt { get; init; }

    public int? MaxUses { get; init; }

    /// <summary>Counted when a checkout it was applied to is paid (FR-CP-06).</summary>
    public int Uses { get; private set; }

    public DateTimeOffset? ArchivedAt { get; private set; }

    /// <summary>The products it applies to; none means every product.</summary>
    public List<Product> Products { get; init; } = [];

    public static string Normalize(string code) => code.Trim().ToUpperInvariant();

    /// <summary>UC-18 steps 2 and 3, recorded in the seller's change history (FR-RP-04).</summary>
    public static Coupon Create(Seller seller, CouponTerms terms, IEnumerable<Product> products, Guid actor,
        DateTimeOffset now)
    {
        var coupon = new Coupon
        {
            Seller = seller,
            Code = terms.Code.Trim(),
            NormalizedCode = Normalize(terms.Code),
            PercentOff = terms.PercentOff,
            AmountOff = terms.AmountOff,
            Currency = terms.Currency,
            Duration = terms.Duration,
            DurationPeriods = terms.DurationPeriods,
            ExpiresAt = terms.ExpiresAt,
            MaxUses = terms.MaxUses,
            Products = [.. products]
        };

        seller.Changes.Add(coupon.Entry(actor, null, now));

        return coupon;
    }

    /// <summary>UC-18 step 4 (FR-CP-03); false, and nothing changes, when it is archived already (AF-07).</summary>
    public bool Archive(Guid actor, DateTimeOffset now)
    {
        if (ArchivedAt is not null)
        {
            return false;
        }

        var before = HistoryJson();
        ArchivedAt = now;
        Seller.Changes.Add(Entry(actor, before, now));

        return true;
    }

    /// <summary>
    ///     FR-CP-04: why the coupon cannot be applied to <paramref name="price" /> at <paramref name="now" />, or
    ///     <see langword="null" /> when it can. A coupon with no products listed applies to every product; a fixed amount
    ///     needs the price to have an amount in its currency.
    /// </summary>
    public CouponRefusal? RefusalFor(Price price, DateTimeOffset now)
    {
        if (ArchivedAt is not null)
        {
            return CouponRefusal.Archived;
        }

        if (ExpiresAt is { } expiry && now >= expiry)
        {
            return CouponRefusal.Expired;
        }

        if (MaxUses is { } limit && Uses >= limit)
        {
            return CouponRefusal.UsedUp;
        }

        if (Products.Count > 0 && Products.All(product => product.PublicId != price.Product.PublicId))
        {
            return CouponRefusal.NotForProduct;
        }

        var amountInCurrency = Currency switch
        {
            null => true,
            "BRL" => price.AmountBrl is not null,
            "USD" => price.AmountUsd is not null,
            _ => false
        };

        return amountInCurrency ? null : CouponRefusal.Currency;
    }

    /// <summary>FR-CP-06: one more use, counted when a checkout with the coupon is paid.</summary>
    public void CountUse() => Uses++;

    public string HistoryJson() => JsonSerializer.Serialize(new
    {
        code = Code,
        percentOff = PercentOff,
        amountOff = AmountOff,
        currency = Currency,
        duration = Duration.ToString(),
        durationPeriods = DurationPeriods,
        expiresAt = ExpiresAt,
        maxUses = MaxUses,
        products = Products.Select(product => product.PublicId),
        archivedAt = ArchivedAt
    }, s_json);

    private ChangeEntry Entry(Guid actor, string? before, DateTimeOffset now) => new()
    {
        Seller = Seller,
        Actor = actor,
        RecordKind = ChangeRecordKind.Coupon,
        RecordId = PublicId,
        Before = before,
        After = HistoryJson(),
        At = now
    };
}
