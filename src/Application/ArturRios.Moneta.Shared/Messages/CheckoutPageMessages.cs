namespace ArturRios.Moneta.Shared.Messages;

/// <summary>The checkout page (UC-20).</summary>
public static class CheckoutPageMessages
{
    /// <summary>AF-01.</summary>
    public const string NotFound = "This checkout does not exist.";

    public const string Retrieved = "Checkout retrieved.";
    public const string DetailsSaved = "Details saved.";
    public const string CouponApplied = "Coupon applied.";
    public const string CouponRemoved = "Coupon removed.";
    public const string CardEntryReady = "Card entry ready.";

    /// <summary>Step 10.</summary>
    public const string Paid = "Payment confirmed.";

    /// <summary>The company has the payment pending, or its outcome is being settled (FR-GW-16).</summary>
    public const string Processing = "Your payment is being confirmed.";

    /// <summary>Step 8 (FR-CK-12).</summary>
    public const string NeedsCustomer = "Your bank asks you to confirm the payment.";

    /// <summary>UC-24 steps 3 and 4: a manual Pix payment waits for the customer to pay and the seller to confirm.</summary>
    public const string ManualPixWaiting = "Pay with Pix from your bank's app; the seller confirms the payment.";

    /// <summary>UC-24 AF-01 (FR-CK-19).</summary>
    public const string ManualPixNotOffered = "Pix is not offered for this checkout.";

    /// <summary>A method of §5.7 that no release takes yet: Pix through a company, Pix Automático, PayPal.</summary>
    public const string MethodNotOffered = "This payment method is not offered.";

    /// <summary>AF-08 (FR-CK-13).</summary>
    public const string Declined = "The card was declined. Try another card.";

    /// <summary>AF-15 (FR-CK-32, BR-55).</summary>
    public const string CardCurrencyMismatch =
        "A card issued in Brazil pays in BRL only: choose Brazil as your billing country.";

    /// <summary>
    ///     AF-06: the company failed without acting; the card fields are loaded again, from the next account of the
    ///     order.
    /// </summary>
    public const string CardAccountFailed = "The payment company could not take your card. Enter it again.";

    /// <summary>AF-07.</summary>
    public const string CardUnavailable = "Card payment is unavailable right now. Try again later.";

    /// <summary>AF-02, and a payment already under way.</summary>
    public const string NotPayable = "This checkout can no longer be paid.";

    public const string DetailsMissing = "Give your details before paying.";

    /// <summary>AF-03 (FR-CK-08).</summary>
    public const string NoAmountInCurrency = "This product cannot be bought from your country.";

    /// <summary>AF-05 (FR-CK-09).</summary>
    public const string CardNotOffered = "Card payment is not offered for this currency.";

    /// <summary>A one-off product a coupon makes free is had without a card.</summary>
    public const string NoCardNeeded = "Nothing is due: no card is needed.";

    public const string CardEntryMissing = "Load the card fields before paying.";

    /// <summary>AF-13 (FR-PL-12).</summary>
    public const string SellerCannotTakePayments = "This seller cannot take payments now.";

    /// <summary>AF-11 (FR-CP-08).</summary>
    public const string CouponCodesNotAllowed = "This checkout does not take coupon codes.";

    /// <summary>AF-04.</summary>
    public const string NameInvalid = "Your name is required, at most 200 characters.";

    public const string CountryInvalid = "Choose a known billing country.";
    public const string TaxNumberRequired = "Your CPF or CNPJ is required.";
    public const string TaxNumberInvalid = "This CPF or CNPJ is not valid.";
    public const string EntryTokenRequired = "The card is missing.";
    public const string CouponCodeRequired = "Type a coupon code.";

    /// <summary>AF-17 (FR-CK-36).</summary>
    public const string EmailFixed = "This checkout's email was given by the app and cannot be changed.";

    /// <summary>AF-18 (FR-CK-37): the details are saved and a code went to the email.</summary>
    public const string EmailCodeSent = "We sent a code to this email: type it to go on.";

    /// <summary>AF-18: a payment waits for the email's code.</summary>
    public const string EmailCodeRequired = "Confirm your email with the code we sent to it first.";

    public const string EmailCodeMissing = "Type the code we sent to your email.";
    public const string EmailCodeWrong = "This code is not right.";
    public const string EmailCodeSpent = "This code no longer works: ask for a new one.";
    public const string EmailConfirmed = "Email confirmed.";
    public const string TooManyCodes = "Too many codes were sent to this email; try again later.";
}

public static class CheckoutPageMessageMap
{
    public static readonly IReadOnlyDictionary<string, int> StatusCodes = new Dictionary<string, int>
    {
        [CheckoutPageMessages.NotFound] = 404,
        [CheckoutPageMessages.Processing] = 202,
        [CheckoutPageMessages.NeedsCustomer] = 202,
        [CheckoutPageMessages.ManualPixWaiting] = 202,
        [CheckoutPageMessages.ManualPixNotOffered] = 409,
        [CheckoutPageMessages.MethodNotOffered] = 409,
        [CheckoutPageMessages.Declined] = 402,
        [CheckoutPageMessages.CardCurrencyMismatch] = 402,
        [CheckoutPageMessages.CardUnavailable] = 503,
        [CheckoutPageMessages.CardAccountFailed] = 503,
        [CheckoutPageMessages.NotPayable] = 409,
        [CheckoutPageMessages.DetailsMissing] = 409,
        [CheckoutPageMessages.NoAmountInCurrency] = 409,
        [CheckoutPageMessages.CardNotOffered] = 409,
        [CheckoutPageMessages.CardEntryMissing] = 409,
        [CheckoutPageMessages.NoCardNeeded] = 409,
        [CheckoutPageMessages.SellerCannotTakePayments] = 403,
        [CheckoutPageMessages.CouponCodesNotAllowed] = 403,
        [CheckoutPageMessages.NameInvalid] = 400,
        [CheckoutPageMessages.CountryInvalid] = 400,
        [CheckoutPageMessages.TaxNumberRequired] = 400,
        [CheckoutPageMessages.TaxNumberInvalid] = 400,
        [CheckoutPageMessages.EntryTokenRequired] = 400,
        [CheckoutPageMessages.CouponCodeRequired] = 400,
        [CheckoutPageMessages.EmailFixed] = 400,
        [CheckoutPageMessages.EmailCodeMissing] = 400,
        [CheckoutPageMessages.EmailCodeWrong] = 400,
        [CheckoutPageMessages.EmailCodeSpent] = 400,
        [CheckoutPageMessages.EmailCodeRequired] = 409,
        [CheckoutPageMessages.TooManyCodes] = 429,
        [CheckoutMessages.EmailInvalid] = 400,
        [CheckoutMessages.CouponUnknown] = 400,
        [CheckoutMessages.CouponArchived] = 400,
        [CheckoutMessages.CouponExpired] = 400,
        [CheckoutMessages.CouponUsedUp] = 400,
        [CheckoutMessages.CouponNotForProduct] = 400,
        [CheckoutMessages.CouponCurrency] = 400
    };
}
