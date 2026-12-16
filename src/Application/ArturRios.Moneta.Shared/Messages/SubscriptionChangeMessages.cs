namespace ArturRios.Moneta.Shared.Messages;

/// <summary>UC-28: changing a subscription's price, seats or coupon, by its customer, its seller's app or a member.</summary>
public static class SubscriptionChangeMessages
{
    public const string Changed = "The change applies now.";

    public const string Scheduled = "The change is scheduled for the next renewal.";

    public const string Kept = "The subscription keeps its terms, and no change is scheduled.";

    /// <summary>The card's payment is not settled yet: the change applies once it is.</summary>
    public const string Waiting = "The change applies once its payment is confirmed.";

    public const string CouponSet = "The coupon applies from the next bill.";

    public const string CouponRemoved = "The subscription has no coupon.";

    /// <summary>UC-29 step 2.</summary>
    public const string CancelsAtPeriodEnd = "The subscription gives access until its period ends, and is then canceled.";

    /// <summary>UC-29 step 3.</summary>
    public const string CanceledNow = "The subscription is canceled.";

    /// <summary>UC-29 step 5.</summary>
    public const string CancellationUndone = "The cancellation is undone: the subscription renews as before.";

    /// <summary>UC-29 AF-01 (FR-SB-29).</summary>
    public const string AlreadyCanceled =
        "This subscription is canceled and cannot be changed; the customer buys again through a new checkout.";

    /// <summary>UC-29 AF-02.</summary>
    public const string NothingToUndo =
        "This subscription has no cancellation to undo, or its period has already ended.";

    /// <summary>A charge of an open bill may have been taken: the cancellation waits for it (FR-GW-16).</summary>
    public const string PaymentSettling =
        "A payment of this subscription is being confirmed. Try again in a few minutes.";

    /// <summary>UC-28 step 1: the prices a customer may choose from.</summary>
    public const string PricesRetrieved = "Prices retrieved.";

    /// <summary>AF-07.</summary>
    public const string SubscriptionNotFound = "This subscription does not exist.";

    /// <summary>UC-28 step 1: a change names a price, a quantity or both.</summary>
    public const string NothingToChange = "Name a price, a quantity or both.";

    /// <summary>AF-02.</summary>
    public const string QuantityInvalid = "The quantity must be at least 1, and 1 on a price that is not per seat.";

    /// <summary>AF-07: a price of another seller, or none.</summary>
    public const string PriceNotFound = "This price does not exist.";

    /// <summary>AF-01 (FR-SB-24).</summary>
    public const string PriceUnavailable =
        "This price is archived, is not a plan's, or has no amount in the subscription's currency.";

    /// <summary>AF-10 (FR-SB-29).</summary>
    public const string SubscriptionClosed =
        "A suspended or canceled subscription cannot be changed; a suspended one is paid first.";

    /// <summary>A change awaits its payment's confirmation: another waits until it is settled.</summary>
    public const string ChangeWaiting = "A change is waiting for its payment to be confirmed. Try again shortly.";

    /// <summary>AF-05.</summary>
    public const string Declined =
        "The card could not be charged for the change, so nothing changed. Try again, or choose another card.";

    /// <summary>AF-05: nothing can pay the change.</summary>
    public const string NoCard =
        "The subscription has no card to charge for the change. Add one in the customer area, then try again.";

    /// <summary>FR-CP-07: a coupon is set by its code.</summary>
    public const string CouponRequired = "Give the coupon's code.";

    /// <summary>AF-03 (FR-CP-04).</summary>
    public const string CouponCurrency = "This coupon's amount is in another currency than the subscription's.";

    public static readonly IReadOnlyDictionary<string, int> StatusCodes = new Dictionary<string, int>(
        AppMessages.StatusCodes.Concat(SellerAccessMessages.StatusCodes))
    {
        [Changed] = 200,
        [Scheduled] = 200,
        [Kept] = 200,
        [Waiting] = 202,
        [CouponSet] = 200,
        [CouponRemoved] = 200,
        [PricesRetrieved] = 200,
        [CancelsAtPeriodEnd] = 200,
        [CanceledNow] = 200,
        [CancellationUndone] = 200,
        [AlreadyCanceled] = 409,
        [NothingToUndo] = 409,
        [PaymentSettling] = 409,
        [SubscriptionNotFound] = 404,
        [NothingToChange] = 400,
        [QuantityInvalid] = 400,
        [PriceNotFound] = 404,
        [PriceUnavailable] = 422,
        [SubscriptionClosed] = 409,
        [ChangeWaiting] = 409,
        [Declined] = 402,
        [NoCard] = 402,
        [CouponRequired] = 400,
        [CouponCurrency] = 400,
        [CheckoutMessages.CouponUnknown] = 400,
        [CheckoutMessages.CouponArchived] = 400,
        [CheckoutMessages.CouponExpired] = 400,
        [CheckoutMessages.CouponUsedUp] = 400,
        [CheckoutMessages.CouponNotForProduct] = 400,
        [IdempotencyMessages.KeyTooLong] = 400,
        [IdempotencyMessages.Mismatch] = 422
    };
}
