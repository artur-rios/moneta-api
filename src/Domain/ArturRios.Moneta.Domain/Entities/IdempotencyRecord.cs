using ArturRios.Data.Relational.Core.Entities;

namespace ArturRios.Moneta.Domain.Entities;

/// <summary>
///     The first answer to an App API request sent with an <c>Idempotency-Key</c> (FR-CK-02, System Requirements
///     Document §4.14): a repeat within 24 hours gets it back, and a different request under the same key is refused.
/// </summary>
public class IdempotencyRecord : Entity<long>
{
    public const int KeyMaxLength = 255;

    public static readonly TimeSpan Lifetime = TimeSpan.FromHours(24);

    public long SellerId { get; init; }

    public string Key { get; init; } = string.Empty;

    /// <summary>SHA-256 of the request's method, path and body.</summary>
    public byte[] RequestHash { get; init; } = [];

    public int StatusCode { get; init; }

    /// <summary>The answer's body, as JSON.</summary>
    public string Response { get; init; } = "{}";

    public DateTimeOffset CreatedAt { get; init; }

    public DateTimeOffset ExpiresAt { get; init; }

    public bool Matches(byte[] requestHash) => RequestHash.AsSpan().SequenceEqual(requestHash);
}
