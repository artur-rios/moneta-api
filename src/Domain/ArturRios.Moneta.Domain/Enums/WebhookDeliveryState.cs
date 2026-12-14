namespace ArturRios.Moneta.Domain.Enums;

/// <summary>Where a delivery of an event to an integration stands (FR-EV-09).</summary>
public enum WebhookDeliveryState
{
    /// <summary>Waiting for its next attempt.</summary>
    Pending,

    /// <summary>The endpoint answered 2xx.</summary>
    Delivered,

    /// <summary>Retried for 3 days without a 2xx, or its endpoint was removed or integration deleted.</summary>
    GivenUp
}
