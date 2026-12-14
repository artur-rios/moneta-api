using System.Text.Json.Serialization;
using ArturRios.Mediator.Command;

namespace ArturRios.Moneta.Command.Input;

/// <summary><c>POST /api/sellers/{sellerId}/integrations</c> (UC-13 step 2).</summary>
public class CreateIntegrationCommand : BaseCommand
{
    /// <summary>At most 100 characters; unique among the seller's integrations, ignoring case.</summary>
    public string? Name { get; set; }

    [JsonIgnore]
    public Guid SellerId { get; set; }

    [JsonIgnore]
    public Guid ActingIdentityId { get; set; }
}

/// <summary><c>DELETE /api/sellers/{sellerId}/integrations/{id}</c> (UC-13 step 6).</summary>
public class DeleteIntegrationCommand : BaseCommand
{
    [JsonIgnore]
    public Guid SellerId { get; set; }

    [JsonIgnore]
    public Guid IntegrationId { get; set; }

    [JsonIgnore]
    public Guid ActingIdentityId { get; set; }
}

/// <summary><c>POST /api/sellers/{sellerId}/integrations/{id}/api-keys</c> (UC-13 step 3).</summary>
public class CreateApiKeyCommand : BaseCommand
{
    [JsonIgnore]
    public Guid SellerId { get; set; }

    [JsonIgnore]
    public Guid IntegrationId { get; set; }

    [JsonIgnore]
    public Guid ActingIdentityId { get; set; }
}

/// <summary><c>DELETE /api/sellers/{sellerId}/integrations/{id}/api-keys/{keyId}</c> (UC-13 step 4).</summary>
public class RevokeApiKeyCommand : BaseCommand
{
    [JsonIgnore]
    public Guid SellerId { get; set; }

    [JsonIgnore]
    public Guid IntegrationId { get; set; }

    [JsonIgnore]
    public Guid KeyId { get; set; }

    [JsonIgnore]
    public Guid ActingIdentityId { get; set; }
}

/// <summary><c>PUT /api/sellers/{sellerId}/integrations/{id}/webhook-endpoint</c> (UC-14 steps 1 to 3, AF-03).</summary>
public class SetWebhookEndpointCommand : BaseCommand
{
    /// <summary>An <c>https</c> address, at most 2000 characters.</summary>
    public string? Url { get; set; }

    [JsonIgnore]
    public Guid SellerId { get; set; }

    [JsonIgnore]
    public Guid IntegrationId { get; set; }

    [JsonIgnore]
    public Guid ActingIdentityId { get; set; }
}

/// <summary><c>POST /api/sellers/{sellerId}/integrations/{id}/webhook-endpoint/secret</c> (UC-14 step 4).</summary>
public class ReplaceWebhookSecretCommand : BaseCommand
{
    [JsonIgnore]
    public Guid SellerId { get; set; }

    [JsonIgnore]
    public Guid IntegrationId { get; set; }

    [JsonIgnore]
    public Guid ActingIdentityId { get; set; }
}

/// <summary><c>DELETE /api/sellers/{sellerId}/integrations/{id}/webhook-endpoint</c> (UC-14 step 5).</summary>
public class RemoveWebhookEndpointCommand : BaseCommand
{
    [JsonIgnore]
    public Guid SellerId { get; set; }

    [JsonIgnore]
    public Guid IntegrationId { get; set; }

    [JsonIgnore]
    public Guid ActingIdentityId { get; set; }
}

/// <summary><c>POST /api/sellers/{sellerId}/integrations/{id}/events/{eventId}/resend</c> (UC-15 step 6).</summary>
public class ResendEventCommand : BaseCommand
{
    [JsonIgnore]
    public Guid SellerId { get; set; }

    [JsonIgnore]
    public Guid IntegrationId { get; set; }

    [JsonIgnore]
    public Guid EventId { get; set; }

    [JsonIgnore]
    public Guid ActingIdentityId { get; set; }
}
