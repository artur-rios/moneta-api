using ArturRios.Util.Http;

namespace ArturRios.Moneta.Shared.Messages;

/// <summary>A payment company's notification at an account's address (FR-GW-07 – FR-GW-13).</summary>
public static class NotificationMessages
{
    /// <summary>Applied now, or already applied: the company need not send it again (FR-GW-13).</summary>
    public const string Applied = "Notification applied.";

    /// <summary>A verified notification of a kind nothing here acts on.</summary>
    public const string Ignored = "Notification ignored.";

    /// <summary>No account has this address, or it is another company's.</summary>
    public const string AccountNotFound = "No payment account has this notification address.";

    /// <summary>AF-09 (FR-GW-12): nothing changed.</summary>
    public const string Refused = "The notification could not be verified.";

    /// <summary>
    ///     The notification could not be verified or applied now; the company sends it again.
    /// </summary>
    public const string Unavailable = "The notification cannot be applied now. Send it again later.";
}

public static class NotificationMessageMap
{
    public static readonly IReadOnlyDictionary<string, int> StatusCodes = new Dictionary<string, int>
    {
        [NotificationMessages.Applied] = HttpStatusCodes.Ok,
        [NotificationMessages.Ignored] = HttpStatusCodes.Ok,
        [NotificationMessages.AccountNotFound] = HttpStatusCodes.NotFound,
        [NotificationMessages.Refused] = HttpStatusCodes.BadRequest,
        [NotificationMessages.Unavailable] = HttpStatusCodes.ServiceUnavailable
    };
}
