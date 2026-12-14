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
        [CustomerAreaMessages.LinkRefused] = 410
    };
}
