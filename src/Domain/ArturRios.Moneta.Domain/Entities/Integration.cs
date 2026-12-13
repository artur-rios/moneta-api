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

    /// <summary>Where it receives events, if anywhere (UC-14).</summary>
    public WebhookEndpoint? Endpoint { get; private set; }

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

    /// <summary>
    ///     UC-14 steps 1 to 3 (FR-EV-01, FR-EV-02): the first endpoint, with its secret as the protector
    ///     <paramref name="storedSecret" />. An endpoint already set changes its address instead.
    /// </summary>
    public void SetEndpoint(string url, string storedSecret, int keyVersion, Guid actor, DateTimeOffset now)
    {
        if (Endpoint is not null)
        {
            throw new InvalidOperationException("The integration already has an endpoint.");
        }

        var before = HistoryJson();
        var endpoint = new WebhookEndpoint { Integration = this, Url = url.Trim(), SecretSetAt = now };

        endpoint.StoreSecret(storedSecret, keyVersion);
        Endpoint = endpoint;
        Seller.Changes.Add(Entry(actor, before, now));
    }

    /// <summary>UC-14 AF-03: the address changes and the secret stays the same.</summary>
    public void ChangeEndpointUrl(string url, Guid actor, DateTimeOffset now)
    {
        var endpoint = Endpoint ?? throw new InvalidOperationException("The integration has no endpoint.");
        var before = HistoryJson();

        endpoint.Url = url.Trim();
        Seller.Changes.Add(Entry(actor, before, now));
    }

    /// <summary>UC-14 step 4 (FR-EV-03): the new secret signs from now on, the old one no more.</summary>
    public void ReplaceEndpointSecret(string storedSecret, int keyVersion, Guid actor, DateTimeOffset now)
    {
        var endpoint = Endpoint ?? throw new InvalidOperationException("The integration has no endpoint.");
        var before = HistoryJson();

        endpoint.StoreSecret(storedSecret, keyVersion);
        endpoint.SecretSetAt = now;
        Seller.Changes.Add(Entry(actor, before, now));
    }

    /// <summary>UC-14 step 5 (FR-EV-04); false, and nothing recorded, when there is none.</summary>
    public bool RemoveEndpoint(Guid actor, DateTimeOffset now)
    {
        if (Endpoint is null)
        {
            return false;
        }

        var before = HistoryJson();

        Endpoint = null;
        Seller.Changes.Add(Entry(actor, before, now));

        return true;
    }

    /// <summary>UC-13 step 6 (FR-IN-08): every active key is revoked with it, and its endpoint removed.</summary>
    public void Delete(Guid actor, DateTimeOffset now)
    {
        var before = HistoryJson();

        foreach (var key in ActiveKeys.ToList())
        {
            key.Revoke(now);
        }

        Endpoint = null;
        DeletedAt = now;
        Seller.Changes.Add(Entry(actor, before, now));
    }

    /// <summary>The values the change history keeps: never a key, its hash, nor a signing secret (FR-RP-04).</summary>
    public string HistoryJson() => JsonSerializer.Serialize(new
    {
        name = Name,
        keys = ActiveKeys.Select(key => new { id = key.PublicId, prefix = key.Prefix }),
        webhookUrl = Endpoint?.Url,
        webhookSecretSetAt = Endpoint?.SecretSetAt,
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
