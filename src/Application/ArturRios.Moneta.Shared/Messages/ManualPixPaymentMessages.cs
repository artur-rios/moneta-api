namespace ArturRios.Moneta.Shared.Messages;

/// <summary>UC-24: an Owner or Admin confirms or rejects the pending manual Pix payments of their seller.</summary>
public static class ManualPixPaymentMessages
{
    public const string Retrieved = "Manual Pix payments retrieved.";

    /// <summary>Step 7.</summary>
    public const string Confirmed = "Manual Pix payment confirmed.";

    /// <summary>AF-06 (FR-CK-31): the checkout had expired or been canceled, so the payment paid for nothing.</summary>
    public const string ConfirmedLate =
        "Manual Pix payment confirmed after its checkout ended: return the money to the customer outside Moneta.";

    /// <summary>AF-02.</summary>
    public const string Rejected = "Manual Pix payment rejected.";

    /// <summary>AF-04.</summary>
    public const string NotFound = "No manual Pix payment of this seller has that identifier.";

    /// <summary>AF-05.</summary>
    public const string AlreadySettled = "This manual Pix payment was already confirmed or rejected.";

    /// <summary>Another member's answer, or the checkout's expiry, was saved first: nothing of this one was.</summary>
    public const string ChangedMeanwhile = "This manual Pix payment changed meanwhile. Read the list again.";

    public static readonly IReadOnlyDictionary<string, int> StatusCodes = DataAccessMessageMap.CombinedWith(
        new Dictionary<string, int>(SellerAccessMessages.StatusCodes)
        {
            [Retrieved] = 200,
            [Confirmed] = 200,
            [ConfirmedLate] = 200,
            [Rejected] = 200,
            [NotFound] = 404,
            [AlreadySettled] = 409,
            [ChangedMeanwhile] = 409
        });
}
