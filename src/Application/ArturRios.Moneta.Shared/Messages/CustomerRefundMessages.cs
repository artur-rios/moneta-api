namespace ArturRios.Moneta.Shared.Messages;

/// <summary>UC-33: a customer asks for a payment's refund within 7 days.</summary>
public static class CustomerRefundMessages
{
    /// <summary>AF-06.</summary>
    public const string PaymentNotFound = "You have no payment with that identifier.";

    /// <summary>AF-01, AF-05.</summary>
    public const string AskSeller =
        "This payment is not refunded automatically: 7 days have passed, or it was paid outside a payment company. Ask the seller.";

    /// <summary>AF-02.</summary>
    public const string Disputed = "This payment is disputed with your bank, so it cannot be refunded here.";

    /// <summary>AF-03.</summary>
    public const string AlreadyRefunded = "This payment was already refunded.";

    public static readonly IReadOnlyDictionary<string, int> StatusCodes = new Dictionary<string, int>(
        RefundMessages.StatusCodes)
    {
        [PaymentNotFound] = 404,
        [AskSeller] = 409,
        [Disputed] = 409,
        [AlreadyRefunded] = 409,
        [SubscriptionChangeMessages.PaymentSettling] = 409
    };
}
