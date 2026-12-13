using ArturRios.Moneta.Domain.Entities;

namespace ArturRios.Moneta.Shared.Apps;

/// <summary>
///     An integration as every member reads it, with its active keys (FR-IN-06) and its webhook endpoint, if set
///     (UC-14).
/// </summary>
public sealed record IntegrationView(
    Guid Id,
    string Name,
    DateTimeOffset? DeletedAt,
    IReadOnlyList<ApiKeyView> Keys,
    WebhookEndpointView? WebhookEndpoint)
{
    public static IntegrationView From(Integration integration) => new(integration.PublicId, integration.Name,
        integration.DeletedAt, [.. integration.ActiveKeys.OrderBy(key => key.CreatedAt).Select(ApiKeyView.From)],
        integration.Endpoint is null ? null : WebhookEndpointView.From(integration.Endpoint));
}

/// <summary>A webhook endpoint as listed: its address and when its secret was set, never the secret (FR-EV-02).</summary>
public sealed record WebhookEndpointView(string Url, DateTimeOffset SecretSetAt)
{
    public static WebhookEndpointView From(WebhookEndpoint endpoint) => new(endpoint.Url, endpoint.SecretSetAt);
}

/// <summary>An API key as listed: its prefix and times, never the key itself nor its hash (FR-IN-06).</summary>
public sealed record ApiKeyView(
    Guid Id,
    string Prefix,
    DateTimeOffset CreatedAt,
    DateTimeOffset? LastUsedAt,
    DateTimeOffset? RevokedAt)
{
    public static ApiKeyView From(ApiKey key) =>
        new(key.PublicId, key.Prefix, key.CreatedAt, key.LastUsedAt, key.RevokedAt);
}
