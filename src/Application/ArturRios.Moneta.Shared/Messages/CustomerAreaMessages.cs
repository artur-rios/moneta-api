namespace ArturRios.Moneta.Shared.Messages;

/// <summary>Session links and customer sessions (UC-37, UC-38).</summary>
public static class CustomerAreaMessages
{
    public const string LinkCreated = "The session link was created.";

    /// <summary>UC-37 AF-02: unknown, deleted, or of another seller (FR-AU-06).</summary>
    public const string CustomerNotFound = "This customer does not exist.";

    public const string ReturnUrlInvalid = "The return address must be an absolute https address of at most 2000 characters.";

    public const string SessionOpened = "The customer session was opened.";

    /// <summary>UC-37 AF-03 (FR-CA-03): used, expired or unknown, told apart for nobody.</summary>
    public const string LinkRefused = "This link was already used or has expired.";

    /// <summary>UC-38 step 2 (FR-CA-02): the one answer, whether or not the email is a customer's.</summary>
    public const string LinkRequested = "If this email belongs to a customer, a sign-in link is on its way.";

    /// <summary>UC-38 AF-03.</summary>
    public const string EmailInvalid = "Enter a valid email address.";

    /// <summary>UC-39 step 1 (FR-CA-04).</summary>
    public const string SubscriptionsRetrieved = "Your subscriptions were retrieved.";

    /// <summary>UC-39 step 2 (FR-CA-05).</summary>
    public const string BillsRetrieved = "Your bills were retrieved.";

    public const string DetailsRetrieved = "Your billing details were retrieved.";

    /// <summary>UC-39 step 3 (FR-CA-06).</summary>
    public const string DetailsSaved = "Your billing details were saved.";

    /// <summary>UC-39 AF-02: each names its field.</summary>
    public const string NameInvalid = "Your name is required, at most 200 characters.";

    public const string CountryInvalid = "Choose a known billing country.";
    public const string TaxNumberInvalid = "This CPF or CNPJ is not valid.";

    /// <summary>A customer in Brazil of a seller with invoices on keeps a CPF or CNPJ, as at checkout.</summary>
    public const string TaxNumberRequired = "Your CPF or CNPJ is required.";

    /// <summary>UC-39 step 5 (FR-CA-08, FR-AU-11).</summary>
    public const string SignedOut = "You were signed out.";

    /// <summary>UC-36 step 2 (FR-CA-05).</summary>
    public const string ReceiptRetrieved = "Your receipt was retrieved.";

    /// <summary>Not a receipt of the session's customer (FR-AU-12).</summary>
    public const string ReceiptNotFound = "This receipt does not exist.";

    /// <summary>NFR-11: too many requests for one email; the same words as the per-address limit's.</summary>
    public const string TooManyRequests = "Too many requests; try again later.";
}

public static class CustomerAreaMessageMap
{
    public static readonly IReadOnlyDictionary<string, int> StatusCodes = new Dictionary<string, int>(
        AppMessages.StatusCodes)
    {
        [CustomerAreaMessages.LinkCreated] = 201,
        [CustomerAreaMessages.CustomerNotFound] = 404,
        [CustomerAreaMessages.ReturnUrlInvalid] = 400,
        [CustomerAreaMessages.SessionOpened] = 201,
        [CustomerAreaMessages.LinkRefused] = 410,
        [CustomerAreaMessages.LinkRequested] = 202,
        [CustomerAreaMessages.SubscriptionsRetrieved] = 200,
        [CustomerAreaMessages.BillsRetrieved] = 200,
        [CustomerAreaMessages.DetailsRetrieved] = 200,
        [CustomerAreaMessages.DetailsSaved] = 200,
        [CustomerAreaMessages.NameInvalid] = 400,
        [CustomerAreaMessages.CountryInvalid] = 400,
        [CustomerAreaMessages.TaxNumberInvalid] = 400,
        [CustomerAreaMessages.TaxNumberRequired] = 400,
        [CustomerAreaMessages.SignedOut] = 200,
        [CustomerAreaMessages.EmailInvalid] = 400,
        [CustomerAreaMessages.TooManyRequests] = 429,
        [CustomerAreaMessages.ReceiptRetrieved] = 200,
        [CustomerAreaMessages.ReceiptNotFound] = 404
    };
}
