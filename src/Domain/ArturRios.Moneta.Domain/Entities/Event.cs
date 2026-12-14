using System.Text.Json;
using ArturRios.Data.Relational.Core.Entities;

namespace ArturRios.Moneta.Domain.Entities;

/// <summary>
///     Something an app may need to know (UC-15 step 1, FR-EV-05): its identifier, which every delivery carries
///     (FR-EV-08), its type, its time, and the object it concerns as the App API returns it (FR-EV-12).
/// </summary>
public class Event : Entity<long>
{
    private static readonly JsonSerializerOptions s_json = new(JsonSerializerDefaults.Web);

    public Guid PublicId { get; init; } = Guid.NewGuid();

    public long SellerId { get; init; }

    public Seller Seller { get; init; } = null!;

    /// <summary>One of <see cref="EventTypes.All" />.</summary>
    public string Type { get; init; } = string.Empty;

    /// <summary>The object the event concerns, as JSON: never a secret nor card data (FR-EV-12).</summary>
    public string Payload { get; init; } = "{}";

    public DateTimeOffset CreatedAt { get; init; }

    /// <summary>Records an event of <paramref name="type" /> about <paramref name="data" />.</summary>
    public static Event Record(Seller seller, string type, object data, DateTimeOffset now) => new()
    {
        Seller = seller,
        Type = type,
        Payload = JsonSerializer.Serialize(data, data.GetType(), s_json),
        CreatedAt = now
    };
}
