namespace ArturRios.Moneta.Shared.Messages;

/// <summary>Opening a checkout (UC-19) and the App API's catalogue.</summary>
public static class CheckoutMessages
{
    public const string ProductsRetrieved = "Products retrieved.";

    /// <summary><c>GET /api/v1/checkouts/{id}</c> (§5.9, FR-CK-21).</summary>
    public const string CheckoutRetrieved = "Checkout retrieved.";
    public const string Opened = "Checkout opened.";
    public const string Canceled = "Checkout canceled.";

    /// <summary>UC-25 AF-02: none of the key's seller has it.</summary>
    public const string CheckoutNotFound = "This checkout does not exist.";

    /// <summary>UC-25 AF-03: Paid, Expired, Canceled, past its expiry, or settling a payment.</summary>
    public const string NotOpen = "This checkout is no longer open.";

    /// <summary>Another change was saved first, such as the customer starting a payment.</summary>
    public const string ChangedMeanwhile = "The checkout changed while it was being canceled; try again.";

    /// <summary>AF-03: a price unknown or of another seller (FR-AU-07).</summary>
    public const string PriceNotFound = "This price does not exist.";

    /// <summary>AF-07.</summary>
    public const string CustomerNotFound = "This customer does not exist.";

    /// <summary>AF-04 (FR-CK-04).</summary>
    public const string ProductArchived = "This price's product is archived.";

    public const string PriceArchived = "This price is archived.";

    /// <summary>AF-05 (FR-CK-03).</summary>
    public const string QuantityTooLow = "The quantity must be at least 1.";

    public const string QuantityNotPerSeat = "A quantity above 1 needs a per-seat price.";

    /// <summary>AF-06 (FR-CP-04), one message per reason.</summary>
    public const string CouponUnknown = "This coupon code does not exist.";

    public const string CouponArchived = "This coupon is archived.";
    public const string CouponExpired = "This coupon has expired.";
    public const string CouponUsedUp = "This coupon has been used up.";
    public const string CouponNotForProduct = "This coupon does not apply to this product.";
    public const string CouponCurrency = "This coupon's amount is in a currency this price has no amount in.";

    /// <summary>AF-08 and AF-11: the request's fields.</summary>
    public const string PriceRequired = "The price is required.";

    public const string CustomerOrEmail = "Give the customer or the email, not both.";
    public const string EmailInvalid = "The email must be a valid address of at most 254 characters.";
    public const string ReferenceTooLong = "The reference must be at most 200 characters.";
    public const string ExpiryPassed = "The expiry must be in the future.";
    public const string ExpiryTooFar = "A checkout expires within 24 hours.";
    public const string SuccessUrlInvalid = "The success address must be an absolute https address of at most 2000 characters.";
    public const string CancelUrlInvalid = "The cancellation address must be an absolute https address of at most 2000 characters.";
    public const string MetadataTooMany = "The metadata has at most 20 entries.";
    public const string MetadataKeyInvalid = "Each metadata key must have 1 to 40 characters.";
    public const string MetadataValueTooLong = "Each metadata value must be at most 500 characters.";
}

public static class CheckoutMessageMap
{
    public static readonly IReadOnlyDictionary<string, int> StatusCodes = new Dictionary<string, int>(
        AppMessages.StatusCodes)
    {
        [CheckoutMessages.Opened] = 201,
        [CheckoutMessages.Canceled] = 200,
        [CheckoutMessages.CheckoutNotFound] = 404,
        [CheckoutMessages.CheckoutRetrieved] = 200,
        [CheckoutMessages.NotOpen] = 409,
        [CheckoutMessages.ChangedMeanwhile] = 409,
        [CheckoutMessages.PriceNotFound] = 404,
        [CheckoutMessages.CustomerNotFound] = 404,
        [CheckoutMessages.ProductArchived] = 409,
        [CheckoutMessages.PriceArchived] = 409,
        [CheckoutMessages.QuantityTooLow] = 400,
        [CheckoutMessages.QuantityNotPerSeat] = 400,
        [CheckoutMessages.CouponUnknown] = 400,
        [CheckoutMessages.CouponArchived] = 400,
        [CheckoutMessages.CouponExpired] = 400,
        [CheckoutMessages.CouponUsedUp] = 400,
        [CheckoutMessages.CouponNotForProduct] = 400,
        [CheckoutMessages.CouponCurrency] = 400,
        [CheckoutMessages.PriceRequired] = 400,
        [CheckoutMessages.CustomerOrEmail] = 400,
        [CheckoutMessages.EmailInvalid] = 400,
        [CheckoutMessages.ReferenceTooLong] = 400,
        [CheckoutMessages.ExpiryPassed] = 400,
        [CheckoutMessages.ExpiryTooFar] = 400,
        [CheckoutMessages.SuccessUrlInvalid] = 400,
        [CheckoutMessages.CancelUrlInvalid] = 400,
        [CheckoutMessages.MetadataTooMany] = 400,
        [CheckoutMessages.MetadataKeyInvalid] = 400,
        [CheckoutMessages.MetadataValueTooLong] = 400
    };
}
