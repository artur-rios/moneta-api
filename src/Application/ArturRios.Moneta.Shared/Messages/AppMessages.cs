namespace ArturRios.Moneta.Shared.Messages;

/// <summary>What every App API request may be refused for (FR-AU-09, FR-PL-12).</summary>
public static class AppMessages
{
    /// <summary>The key's integration was deleted, or its key revoked, after the key was checked.</summary>
    public const string KeyRefused = "This API key is missing, unknown or revoked.";

    /// <summary>FR-PL-12: a suspended seller's apps can neither read nor change anything.</summary>
    public const string SellerSuspended = "This seller is suspended.";

    public static readonly IReadOnlyDictionary<string, int> StatusCodes = new Dictionary<string, int>
    {
        [KeyRefused] = 401,
        [SellerSuspended] = 403
    };
}

/// <summary>The App API's <c>Idempotency-Key</c> header (FR-CK-02).</summary>
public static class IdempotencyMessages
{
    public const string KeyTooLong = "The idempotency key must be at most 255 characters.";

    /// <summary>UC-19 AF-10.</summary>
    public const string Mismatch = "This idempotency key was already used for a different request.";
}

/// <summary>
///     <c>GET /api/v1/subscriptions/{id}</c> (§5.9): an app reads its seller's subscription, with whether it gives
///     access (FR-EV-13).
/// </summary>
public static class AppSubscriptionMessages
{
    public const string Retrieved = "The subscription was retrieved.";

    /// <summary>No subscription of the key's seller has that identifier (FR-AU-07).</summary>
    public const string NotFound = SubscriptionChangeMessages.SubscriptionNotFound;

    public static readonly IReadOnlyDictionary<string, int> StatusCodes = new Dictionary<string, int>(
        AppMessages.StatusCodes)
    {
        [Retrieved] = 200,
        [NotFound] = 404
    };
}
