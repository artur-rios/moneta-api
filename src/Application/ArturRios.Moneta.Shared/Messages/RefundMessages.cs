namespace ArturRios.Moneta.Shared.Messages;

/// <summary>UC-34: an Owner or Admin refunds a payment, in full or in part.</summary>
public static class RefundMessages
{
    /// <summary>Step 4: the company returned the money.</summary>
    public const string Succeeded = "The payment was refunded.";

    /// <summary>Step 3: the company has not settled it yet, or its answer was lost; its events settle it (FR-RF-08).</summary>
    public const string Processing = "The refund is being confirmed by the payment company.";

    /// <summary>AF-06.</summary>
    public const string PaymentNotFound = "No payment of this seller has that identifier.";

    /// <summary>AF-01.</summary>
    public const string AmountInvalid = "The amount must be more than zero and at most what remains to refund.";

    /// <summary>AF-01: the payment did not succeed, or was refunded in full.</summary>
    public const string NothingLeft = "Nothing remains to refund of this payment.";

    /// <summary>AF-02 (FR-RF-06).</summary>
    public const string PastTimeLimit = "The payment company no longer refunds this payment: its time limit has passed.";

    /// <summary>One refund of a payment at a time, so two never return more than it took.</summary>
    public const string RefundPending =
        "A refund of this payment is still being confirmed. Try again once it is settled.";

    /// <summary>The company refused the refund.</summary>
    public const string Declined = "The payment company refused the refund.";

    /// <summary>AF-04: the company reports the refund failed.</summary>
    public const string Failed = "The payment company could not make the refund.";

    /// <summary>AF-03: the company failed before taking the refund; nothing was refunded.</summary>
    public const string CompanyUnavailable = "The payment company could not be reached; nothing was refunded. Try again.";

    public static readonly IReadOnlyDictionary<string, int> StatusCodes = new Dictionary<string, int>(
        AppMessages.StatusCodes.Concat(SellerAccessMessages.StatusCodes))
    {
        [Succeeded] = 201,
        [Processing] = 202,
        [PaymentNotFound] = 404,
        [AmountInvalid] = 400,
        [NothingLeft] = 400,
        [PastTimeLimit] = 422,
        [RefundPending] = 409,
        [Declined] = 422,
        [Failed] = 422,
        [CompanyUnavailable] = 503
    };
}
