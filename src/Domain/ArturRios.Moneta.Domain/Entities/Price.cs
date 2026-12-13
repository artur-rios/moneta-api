using System.Text.Json;
using ArturRios.Data.Relational.Core.Entities;
using ArturRios.Moneta.Domain.Enums;

namespace ArturRios.Moneta.Domain.Entities;

/// <summary>
///     What a price charges (FR-CT-05): an amount in BRL, in USD or both, in whole minor units, and, for a plan, its
///     interval, trial and per-seat setting.
/// </summary>
public sealed record PriceTerms(long? AmountBrl, long? AmountUsd, PriceInterval? Interval, int? TrialDays, bool PerSeat);

/// <summary>
///     A product's price (System Requirements Document §4.7). Once a checkout has used it, its terms never change
///     (BR-20); archived, it is left out of new checkouts and its subscriptions continue (BR-21).
/// </summary>
public class Price : Entity<long>
{
    public const int MinTrialDays = 1;
    public const int MaxTrialDays = 365;

    private static readonly JsonSerializerOptions s_json = new(JsonSerializerDefaults.Web);

    public Guid PublicId { get; init; } = Guid.NewGuid();

    public long ProductId { get; init; }

    public Product Product { get; init; } = null!;

    /// <summary>In centavos.</summary>
    public long? AmountBrl { get; private set; }

    /// <summary>In cents.</summary>
    public long? AmountUsd { get; private set; }

    /// <summary>Monthly or Yearly for a plan; null for a one-off product.</summary>
    public PriceInterval? Interval { get; private set; }

    public int? TrialDays { get; private set; }

    public bool PerSeat { get; private set; }

    /// <summary>When a checkout first used it; from then on its terms are frozen (FR-CT-07).</summary>
    public DateTimeOffset? UsedAt { get; private set; }

    public DateTimeOffset? ArchivedAt { get; private set; }

    public PriceTerms Terms => new(AmountBrl, AmountUsd, Interval, TrialDays, PerSeat);

    public bool Frozen => UsedAt is not null;

    /// <summary>UC-17 step 2, recorded in the seller's change history (FR-RP-04).</summary>
    public static Price Create(Product product, PriceTerms terms, Guid actor, DateTimeOffset now)
    {
        var price = new Price { Product = product };
        price.Apply(terms);
        product.Seller.Changes.Add(price.Entry(actor, null, now));

        return price;
    }

    /// <summary>
    ///     UC-17 step 3: false, and nothing recorded, when the terms are the same. The caller refuses a change to a
    ///     <see cref="Frozen" /> price (FR-CT-07).
    /// </summary>
    public bool Change(PriceTerms terms, Guid actor, DateTimeOffset now)
    {
        if (terms == Terms)
        {
            return false;
        }

        var before = HistoryJson();
        Apply(terms);
        Product.Seller.Changes.Add(Entry(actor, before, now));

        return true;
    }

    /// <summary>A checkout used the price (UC-19); the first use is kept.</summary>
    public void MarkUsed(DateTimeOffset now) => UsedAt ??= now;

    /// <summary>UC-17 step 4 (FR-CT-08); false, and nothing changes, when it is archived already.</summary>
    public bool Archive(Guid actor, DateTimeOffset now)
    {
        if (ArchivedAt is not null)
        {
            return false;
        }

        var before = HistoryJson();
        ArchivedAt = now;
        Product.Seller.Changes.Add(Entry(actor, before, now));

        return true;
    }

    public string HistoryJson() => JsonSerializer.Serialize(new
    {
        productId = Product.PublicId,
        amountBrl = AmountBrl,
        amountUsd = AmountUsd,
        interval = Interval?.ToString(),
        trialDays = TrialDays,
        perSeat = PerSeat,
        archivedAt = ArchivedAt
    }, s_json);

    private void Apply(PriceTerms terms)
    {
        AmountBrl = terms.AmountBrl;
        AmountUsd = terms.AmountUsd;
        Interval = terms.Interval;
        TrialDays = terms.TrialDays;
        PerSeat = terms.PerSeat;
    }

    private ChangeEntry Entry(Guid actor, string? before, DateTimeOffset now) => new()
    {
        Seller = Product.Seller,
        Actor = actor,
        RecordKind = ChangeRecordKind.Price,
        RecordId = PublicId,
        Before = before,
        After = HistoryJson(),
        At = now
    };
}
