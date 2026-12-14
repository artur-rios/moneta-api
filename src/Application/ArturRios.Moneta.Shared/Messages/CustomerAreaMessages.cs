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
        [CustomerAreaMessages.EmailInvalid] = 400,
        [CustomerAreaMessages.TooManyRequests] = 429
    };
}
