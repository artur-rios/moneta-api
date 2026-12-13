using System.Text.Json;
using ArturRios.Data.Relational.Core.Entities;
using ArturRios.Moneta.Domain.Enums;

namespace ArturRios.Moneta.Domain.Entities;

/// <summary>
///     Something a seller sells (System Requirements Document §4.7): a plan or a one-off product, which keeps its kind
///     (BR-19); archived, it is left out of new checkouts and its subscriptions continue (BR-21).
/// </summary>
public class Product : Entity<long>
{
    public const int NameMaxLength = 200;
    public const int DescriptionMaxLength = 2000;

    private static readonly JsonSerializerOptions s_json = new(JsonSerializerDefaults.Web);

    public Guid PublicId { get; init; } = Guid.NewGuid();

    public long SellerId { get; init; }

    public Seller Seller { get; init; } = null!;

    /// <summary>Shown on the checkout; at most 200 characters.</summary>
    public string Name { get; private set; } = string.Empty;

    /// <summary>Shown on the checkout.</summary>
    public string? Description { get; private set; }

    public ProductKind Kind { get; init; }

    public DateTimeOffset? ArchivedAt { get; private set; }

    /// <summary>UC-16 step 2 (FR-CT-01), recorded in the seller's change history (FR-RP-04).</summary>
    public static Product Create(Seller seller, string name, string? description, ProductKind kind, Guid actor,
        DateTimeOffset now)
    {
        var product = new Product
        {
            Seller = seller,
            Name = name.Trim(),
            Description = Clean(description),
            Kind = kind
        };

        seller.Changes.Add(product.Entry(actor, null, now));

        return product;
    }

    /// <summary>UC-16 step 3 (FR-CT-03): false, and nothing recorded, when nothing changes.</summary>
    public bool Change(string name, string? description, Guid actor, DateTimeOffset now)
    {
        var before = HistoryJson();
        var cleanName = name.Trim();
        var cleanDescription = Clean(description);

        if (cleanName == Name && cleanDescription == Description)
        {
            return false;
        }

        Name = cleanName;
        Description = cleanDescription;
        Seller.Changes.Add(Entry(actor, before, now));

        return true;
    }

    /// <summary>UC-16 step 4 (FR-CT-04); false, and nothing changes, when it is archived already (AF-05).</summary>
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

    public string HistoryJson() => JsonSerializer.Serialize(new
    {
        name = Name,
        description = Description,
        kind = Kind.ToString(),
        archivedAt = ArchivedAt
    }, s_json);

    private ChangeEntry Entry(Guid actor, string? before, DateTimeOffset now) => new()
    {
        Seller = Seller,
        Actor = actor,
        RecordKind = ChangeRecordKind.Product,
        RecordId = PublicId,
        Before = before,
        After = HistoryJson(),
        At = now
    };

    private static string? Clean(string? description) =>
        string.IsNullOrWhiteSpace(description) ? null : description.Trim();
}
