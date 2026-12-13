using ArturRios.Moneta.Domain.Entities;
using ArturRios.Util.Http;

namespace ArturRios.Moneta.Shared.Messages;

/// <summary>An integration's webhook endpoint (UC-14).</summary>
public static class WebhookEndpointMessages
{
    public const string Set = "Webhook endpoint set. Copy its signing secret now: it is not shown again.";
    public const string Changed = "Webhook endpoint changed; its signing secret stays the same.";
    public const string SecretReplaced = "Signing secret replaced. Copy it now: it is not shown again.";
    public const string Removed = "Webhook endpoint removed.";

    /// <summary>AF-02 (FR-EV-01).</summary>
    public static readonly string UrlInvalid =
        $"The endpoint must be an https address of at most {WebhookEndpoint.UrlMaxLength} characters.";

    /// <summary>Replacing the secret of an integration without an endpoint.</summary>
    public const string NotSet = "This integration has no webhook endpoint.";
}

public static class WebhookEndpointMessageMap
{
    public static readonly IReadOnlyDictionary<string, int> StatusCodes = DataAccessMessageMap.CombinedWith(
        new Dictionary<string, int>(SellerAccessMessages.StatusCodes)
        {
            [WebhookEndpointMessages.Set] = HttpStatusCodes.Created,
            [WebhookEndpointMessages.Changed] = HttpStatusCodes.Ok,
            [WebhookEndpointMessages.SecretReplaced] = HttpStatusCodes.Ok,
            [WebhookEndpointMessages.Removed] = HttpStatusCodes.Ok,
            [WebhookEndpointMessages.UrlInvalid] = HttpStatusCodes.BadRequest,
            [WebhookEndpointMessages.NotSet] = HttpStatusCodes.NotFound,
            [IntegrationMessages.NotFound] = HttpStatusCodes.NotFound
        });
}
