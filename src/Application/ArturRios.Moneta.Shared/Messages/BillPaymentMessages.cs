namespace ArturRios.Moneta.Shared.Messages;

/// <summary>UC-30: a customer pays an overdue bill, on its page or in the customer area.</summary>
public static class BillPaymentMessages
{
    public const string Retrieved = "The bill.";

    /// <summary>AF-03: no bill has the identifier, or it is another customer's.</summary>
    public const string NotFound = "No bill has that identifier.";

    /// <summary>AF-01.</summary>
    public const string AlreadyPaid = "This bill is paid; nothing is left to pay.";

    /// <summary>AF-02.</summary>
    public const string NoLongerPayable =
        "This bill can no longer be paid: its subscription was canceled. Buy again from the seller's app.";

    /// <summary>The bill is not one the customer pays themselves: it is charged on the subscription's own methods.</summary>
    public const string NotOverdue = "This bill is not overdue; it is charged on its own.";

    /// <summary>FR-PL-12.</summary>
    public const string SellerCannotTakePayments = "The seller cannot take payments right now.";

    /// <summary>A charge of the bill may have been taken: nothing else is charged until it is settled (FR-GW-16).</summary>
    public const string PaymentSettling = "A payment of this bill is being confirmed. Try again in a few minutes.";

    /// <summary>Step 2: no card account of the seller's order takes the bill's currency.</summary>
    public const string CardNotOffered = "The seller takes no card payments in this bill's currency.";

    public const string CardEntryReady = "The card fields are ready.";

    public const string CardEntryMissing = "Load the card fields before paying.";

    public const string EntryTokenRequired = "The card's token is required.";

    /// <summary>AF-04: the company failed without acting; the card fields are loaded again, from the next account.</summary>
    public const string CardAccountFailed = "The payment company could not take your card. Enter it again.";

    /// <summary>AF-04: no account of the order is left.</summary>
    public const string CardUnavailable = "Card payment is unavailable right now. Try again later.";

    /// <summary>Steps 4 and 6.</summary>
    public const string Paid = "The bill is paid.";

    /// <summary>The company has not settled the payment yet; the bill is paid once it does.</summary>
    public const string Processing = "The payment is being confirmed.";

    /// <summary>The customer's bank asks them to confirm (FR-CK-12).</summary>
    public const string NeedsCustomer = "Your bank asks you to confirm the payment.";

    /// <summary>AF-05.</summary>
    public const string Declined = "The card was declined. Try another card.";

    /// <summary>AF-05: a card issued in Brazil on a bill in another currency (BR-55).</summary>
    public const string CardCurrencyMismatch = "A card issued in Brazil pays in BRL only. Use a card issued elsewhere.";

    /// <summary>A saved card's bank asks for a step only typing the card can take.</summary>
    public const string SavedCardNeedsDetails =
        "Your bank asks you to confirm this card. Pay by typing the card's details instead.";

    /// <summary>The customer's saved method to pay with is not theirs, or cannot be used.</summary>
    public const string MethodNotFound = "No saved card of yours has that identifier.";

    public static readonly IReadOnlyDictionary<string, int> StatusCodes = new Dictionary<string, int>
    {
        [Retrieved] = 200,
        [NotFound] = 404,
        [AlreadyPaid] = 409,
        [NoLongerPayable] = 409,
        [NotOverdue] = 409,
        [SellerCannotTakePayments] = 403,
        [PaymentSettling] = 409,
        [CardNotOffered] = 409,
        [CardEntryReady] = 200,
        [CardEntryMissing] = 409,
        [EntryTokenRequired] = 400,
        [CardAccountFailed] = 503,
        [CardUnavailable] = 503,
        [Paid] = 200,
        [Processing] = 202,
        [NeedsCustomer] = 202,
        [Declined] = 402,
        [CardCurrencyMismatch] = 402,
        [SavedCardNeedsDetails] = 402,
        [MethodNotFound] = 404
    };
}
