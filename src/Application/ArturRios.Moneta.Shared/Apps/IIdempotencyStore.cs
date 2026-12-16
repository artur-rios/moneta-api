namespace ArturRios.Moneta.Shared.Apps;

/// <summary>An answer as it was sent: its status and its JSON body.</summary>
public sealed record IdempotentAnswer(int StatusCode, string Body);

/// <summary>What became of a request sent with an <c>Idempotency-Key</c>.</summary>
public abstract record IdempotencyOutcome
{
    /// <summary>It ran now; its own answer stands.</summary>
    public sealed record Ran : IdempotencyOutcome;

    /// <summary>The same request ran before within 24 hours: its first answer, to send again (UC-19 AF-09).</summary>
    public sealed record Replayed(IdempotentAnswer Answer) : IdempotencyOutcome;

    /// <summary>A different request ran under the key within 24 hours (UC-19 AF-10).</summary>
    public sealed record Mismatched : IdempotencyOutcome;
}

/// <summary>
///     FR-CK-02: runs an App API request once per seller and key for 24 hours. Requests under one key wait for each
///     other, and the answer is kept in the same transaction as what the request changed, so a repeat sees either
///     both or neither.
/// </summary>
public interface IIdempotencyStore
{
    /// <param name="sellerId">The seller of the request's API key.</param>
    /// <param name="key">The <c>Idempotency-Key</c> header, at most 255 characters.</param>
    /// <param name="requestHash">Identifies the request: a repeat must hash the same.</param>
    /// <param name="run">Runs the request; returns the answer to keep, or <see langword="null" /> to keep none.</param>
    Task<IdempotencyOutcome> RunOnceAsync(Guid sellerId, string key, byte[] requestHash,
        Func<Task<IdempotentAnswer?>> run, CancellationToken cancellationToken);
}
