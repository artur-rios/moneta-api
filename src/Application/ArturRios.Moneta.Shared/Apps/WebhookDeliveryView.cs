using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;

namespace ArturRios.Moneta.Shared.Apps;

/// <summary>
///     A delivery as members read it (FR-EV-10): the event, where the delivery stands, how many attempts it took, and the
///     last one's time, status code and duration; never the body nor its signature.
/// </summary>
public sealed record WebhookDeliveryView(
    Guid Id,
    Guid EventId,
    string EventType,
    string State,
    int Attempts,
    DateTimeOffset CreatedAt,
    DateTimeOffset? LastAttemptAt,
    int? LastStatusCode,
    int? LastDurationMs,
    DateTimeOffset? NextAttemptAt)
{
    public static WebhookDeliveryView From(WebhookDelivery delivery) => new(delivery.PublicId, delivery.Event.PublicId,
        delivery.Event.Type, delivery.State.ToString(), delivery.Attempts, delivery.CreatedAt, delivery.LastAttemptAt,
        delivery.LastStatusCode, delivery.LastDurationMs,
        delivery.State == WebhookDeliveryState.Pending ? delivery.NextAttemptAt : null);
}
