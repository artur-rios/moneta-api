using ArturRios.Mediator.Command;
using ArturRios.Moneta.Shared.Apps;

namespace ArturRios.Moneta.Command.Output;

/// <summary>An integration as created or deleted.</summary>
public class IntegrationCommandOutput : CommandOutput
{
    public IntegrationView? Integration { get; init; }
}

/// <summary>An API key as created, with the key itself shown this once (FR-IN-02), or as revoked.</summary>
public class ApiKeyCommandOutput : CommandOutput
{
    public ApiKeyView? Key { get; init; }

    /// <summary>The key, only in the answer that creates it.</summary>
    public string? Secret { get; init; }
}

/// <summary>A webhook endpoint as set, changed or removed, with a new signing secret shown this once (FR-EV-02).</summary>
public class WebhookEndpointCommandOutput : CommandOutput
{
    /// <summary>The endpoint; null once removed.</summary>
    public WebhookEndpointView? Endpoint { get; init; }

    /// <summary>The signing secret, only in the answer that generates it: the first set, or a replacement.</summary>
    public string? Secret { get; init; }
}

/// <summary>The delivery an event was queued in for resending (FR-EV-11).</summary>
public class DeliveryCommandOutput : CommandOutput
{
    public WebhookDeliveryView? Delivery { get; init; }
}
