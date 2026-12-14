namespace ArturRios.Moneta.Shared.Messages;

/// <summary>UC-31: a customer adds a card for a subscription, and chooses its default and backup methods.</summary>
public static class PaymentMethodMessages
{
    public const string Listed = "Your saved payment methods.";

    /// <summary>Step 2: the card fields of the first card account of the subscription's currency.</summary>
    public const string CardEntryReady = "The card fields are ready.";

    /// <summary>A card being added, read again.</summary>
    public const string Retrieved = "The card being added.";

    /// <summary>Step 5.</summary>
    public const string Saved = "The card is saved.";

    /// <summary>Step 6.</summary>
    public const string MethodsChosen = "The subscription's payment methods are set.";

    /// <summary>AF-09: the customer's bank asks them to confirm the card.</summary>
    public const string NeedsCustomer = "Your bank asks you to confirm the card.";

    /// <summary>The company has not confirmed the card yet (FR-GW-17).</summary>
    public const string Processing = "The card is being confirmed.";

    /// <summary>AF-06.</summary>
    public const string SubscriptionNotFound = "No subscription of yours has that identifier.";

    /// <summary>AF-06.</summary>
    public const string SetupNotFound = "No card being added of yours has that identifier.";

    /// <summary>AF-06.</summary>
    public const string MethodNotFound = "No saved payment method of yours has that identifier.";

    public const string SubscriptionCanceled = "This subscription is canceled; its payment methods no longer change.";

    public const string AlreadySaved = "This card is already saved.";

    public const string CardNotOffered = "The seller takes no card payments in this subscription's currency.";

    public const string CardEntryMissing = "Load the card fields before saving the card.";

    public const string EntryTokenRequired = "The card's token is required.";

    /// <summary>AF-02.</summary>
    public const string Declined = "The card was declined. Try another card.";

    /// <summary>AF-08 (FR-PM-10).</summary>
    public const string CardCurrencyMismatch =
        "A card issued in Brazil pays in BRL only, so it cannot pay this subscription. Use a card issued elsewhere.";

    /// <summary>AF-01: the company did not take the card; the fields come from the next account.</summary>
    public const string CardAccountFailed = "The payment company could not take your card. Enter it again.";

    /// <summary>AF-01: no account of the order can show its fields.</summary>
    public const string CardUnavailable = "Card payment is unavailable right now. Try again later.";

    /// <summary>Step 6: a subscription is always charged on a default method.</summary>
    public const string DefaultRequired = "Choose the default payment method.";

    /// <summary>AF-05 (FR-PM-05).</summary>
    public const string BackupSameAsDefault = "The backup payment method must differ from the default.";

    /// <summary>AF-10 (FR-PM-05, BR-55).</summary>
    public const string BrazilianCardForOtherCurrency =
        "A card issued in Brazil pays in BRL only: choose another card for this subscription.";

    /// <summary>FR-PM-06: the account that saved it, and alone charges it, takes no payments in the currency.</summary>
    public const string MethodCurrencyNotTaken =
        "This card was saved through an account that takes no payments in this subscription's currency.";

    /// <summary>FR-PM-09: reported revoked, or its account removed.</summary>
    public const string MethodUnusable = "This payment method can no longer be charged; choose another.";

    /// <summary>UC-32 step 4.</summary>
    public const string MethodRemoved = "The payment method is removed.";

    /// <summary>UC-32: the removal and its subscriptions' move could not be saved together.</summary>
    public const string RemovalFailed = "The payment method could not be removed right now. Try again later.";

    public static readonly IReadOnlyDictionary<string, int> StatusCodes = new Dictionary<string, int>
    {
        [Listed] = 200,
        [CardEntryReady] = 200,
        [Retrieved] = 200,
        [Saved] = 200,
        [MethodsChosen] = 200,
        [MethodRemoved] = 200,
        [NeedsCustomer] = 202,
        [Processing] = 202,
        [SubscriptionNotFound] = 404,
        [SetupNotFound] = 404,
        [MethodNotFound] = 404,
        [SubscriptionCanceled] = 409,
        [AlreadySaved] = 409,
        [CardNotOffered] = 409,
        [CardEntryMissing] = 409,
        [EntryTokenRequired] = 400,
        [Declined] = 402,
        [CardCurrencyMismatch] = 402,
        [CardAccountFailed] = 503,
        [CardUnavailable] = 503,
        [RemovalFailed] = 503,
        [DefaultRequired] = 400,
        [BackupSameAsDefault] = 400,
        [BrazilianCardForOtherCurrency] = 400,
        [MethodCurrencyNotTaken] = 400,
        [MethodUnusable] = 409
    };
}
