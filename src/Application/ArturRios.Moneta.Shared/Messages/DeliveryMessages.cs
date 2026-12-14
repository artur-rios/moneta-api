using ArturRios.Util.Http;

namespace ArturRios.Moneta.Shared.Messages;

/// <summary>An integration's deliveries, and resending an event to it (UC-15).</summary>
public static class DeliveryMessages
{
    public const string Retrieved = "Deliveries retrieved.";

    /// <summary>Step 6: the scheduler delivers it with the event's identifier (FR-EV-08, FR-EV-11).</summary>
    public const string Queued = "Event queued for delivery.";

    /// <summary>AF-06.</summary>
    public const string EventNotFound = "This event does not exist in this seller.";
}

public static class DeliveryMessageMap
{
    public static readonly IReadOnlyDictionary<string, int> StatusCodes = DataAccessMessageMap.CombinedWith(
        new Dictionary<string, int>(SellerAccessMessages.StatusCodes)
        {
            [DeliveryMessages.Retrieved] = HttpStatusCodes.Ok,
            [DeliveryMessages.Queued] = HttpStatusCodes.Accepted,
            [DeliveryMessages.EventNotFound] = HttpStatusCodes.NotFound,
            [IntegrationMessages.NotFound] = HttpStatusCodes.NotFound,
            [WebhookEndpointMessages.NotSet] = HttpStatusCodes.NotFound
        });
}
