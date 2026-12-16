using ArturRios.Mediator.Command;

namespace ArturRios.Moneta.Command.Input;

/// <summary>
///     <c>POST /webhooks/{company}/{paymentAccountPublicId}</c>: a payment company's notification, as it arrived
///     (FR-GW-07).
/// </summary>
public class ReceiveNotificationCommand : BaseCommand
{
    public string Company { get; init; } = string.Empty;

    public Guid AccountId { get; init; }

    /// <summary>The request's headers, one value each.</summary>
    public IReadOnlyDictionary<string, string> Headers { get; init; } = new Dictionary<string, string>();

    /// <summary>The body, unparsed: the company's signature covers it byte for byte.</summary>
    public string Body { get; init; } = string.Empty;
}
