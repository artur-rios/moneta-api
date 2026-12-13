using System.Text.Json;
using ArturRios.Data.Relational.Core.Entities;
using ArturRios.Moneta.Domain.Enums;

namespace ArturRios.Moneta.Domain.Entities;

/// <summary>
///     One of a seller's apps (System Requirements Document §4.6): it calls the App API with its API keys, any number of
///     them active at once (FR-IN-04). Deleted, its keys are revoked and nothing is delivered to it (FR-IN-08); the row
///     stays for the change history.
/// </summary>
public class Integration : Entity<long>
{
    public const int NameMaxLength = 100;

    private static readonly JsonSerializerOptions s_json = new(JsonSerializerDefaults.Web);

    public Guid PublicId { get; init; } = Guid.NewGuid();

    public long SellerId { get; init; }

    public Seller Seller { get; init; } = null!;

    /// <summary>At most 100 characters; unique among the seller's integrations not deleted, ignoring case.</summary>
    public string Name { get; init; } = string.Empty;

    /// <summary><see cref="Name" /> upper-cased, which the uniqueness is checked on.</summary>
    public string NormalizedName { get; init; } = string.Empty;

    public DateTimeOffset? DeletedAt { get; private set; }

    public List<ApiKey> ApiKeys { get; init; } = [];

    public IEnumerable<ApiKey> ActiveKeys => ApiKeys.Where(key => key.IsActive);

    public static string Normalize(string name) => name.Trim().ToUpperInvariant();

    /// <summary>UC-13 step 2 (FR-IN-01), recorded in the seller's change history (FR-RP-04).</summary>
    public static Integration Create(Seller seller, string name, Guid actor, DateTimeOffset now)
    {
        var integration = new Integration
        {
            Seller = seller,
            Name = name.Trim(),
            NormalizedName = Normalize(name)
        };

        seller.Changes.Add(integration.Entry(actor, null, now));

        return integration;
    }

    /// <summary>UC-13 step 3 (FR-IN-02, FR-IN-03): the key itself is returned once and never kept.</summary>
    public (ApiKey Key, string Secret) IssueKey(Guid actor, DateTimeOffset now)
    {
        var before = HistoryJson();
        var issued = ApiKey.Issue(this, now);

        ApiKeys.Add(issued.Key);
        Seller.Changes.Add(Entry(actor, before, now));

        return issued;
    }

    /// <summary>UC-13 step 4 (FR-IN-05); false, and nothing recorded, when it is revoked already (AF-06).</summary>
    public bool RevokeKey(ApiKey key, Guid actor, DateTimeOffset now)
    {
        var before = HistoryJson();

        if (!key.Revoke(now))
        {
            return false;
        }

        Seller.Changes.Add(Entry(actor, before, now));

        return true;
    }

    /// <summary>UC-13 step 6 (FR-IN-08): every active key is revoked with it.</summary>
    public void Delete(Guid actor, DateTimeOffset now)
    {
        var before = HistoryJson();

        foreach (var key in ActiveKeys.ToList())
        {
            key.Revoke(now);
        }

        DeletedAt = now;
        Seller.Changes.Add(Entry(actor, before, now));
    }

    /// <summary>The values the change history keeps: never a key nor its hash (FR-RP-04).</summary>
    public string HistoryJson() => JsonSerializer.Serialize(new
    {
        name = Name,
        keys = ActiveKeys.Select(key => new { id = key.PublicId, prefix = key.Prefix }),
        deletedAt = DeletedAt
    }, s_json);

    private ChangeEntry Entry(Guid actor, string? before, DateTimeOffset now) => new()
    {
        Seller = Seller,
        Actor = actor,
        RecordKind = ChangeRecordKind.Integration,
        RecordId = PublicId,
        Before = before,
        After = HistoryJson(),
        At = now
    };
}
