using ArturRios.Moneta.Infrastructure.Configuration;
using ArturRios.Moneta.Infrastructure.Http;
using ArturRios.Moneta.Shared.Health;
using ArturRios.Moneta.Shared.Identity;
using ArturRios.Moneta.Shared.Outbound;
using Microsoft.Extensions.Logging;

namespace ArturRios.Moneta.Infrastructure.Heimdall;

/// <summary>
///     <see cref="IHeimdallClient" /> over the <see cref="HttpClient" /> its registration configures: Heimdall's address,
///     the outbound bounds, no redirect followed and no request logging (<c>AddInfrastructure</c>).
/// </summary>
public sealed class HeimdallClient(
    HttpClient http,
    HeimdallSettings settings,
    OutboundHttpSettings bounds,
    ILogger<HeimdallClient> logger) : IHeimdallClient
{
    /// <summary>Heimdall's readiness probe: 200 when its database answers, 503 when it does not.</summary>
    public const string ReadinessPath = "healthcheck/ready";

    private readonly BoundedJsonSender _sender = new(http, bounds.MaxResponseBytes, "Heimdall", logger);

    /// <summary>Moneta's scope in Heimdall, which most of the identity calls name.</summary>
    public Guid ScopeId => settings.ScopeId;

    public async Task<string> CheckReadinessAsync(CancellationToken cancellationToken)
    {
        var result = await _sender.SendAsync<object>(HttpMethod.Get, ReadinessPath, null, "readiness probe",
            cancellationToken, readBody: false);

        return result switch
        {
            { IsSuccessStatus: true } => HealthStatuses.Healthy,

            // Heimdall answers but cannot work: up, without its database.
            { Failure: ServiceFailure.Unavailable, StatusCode: 503 } => HealthStatuses.Degraded,
            _ => HealthStatuses.Unhealthy
        };
    }

    /// <summary>One bounded request to Heimdall, for the calls the identity use cases add.</summary>
    public Task<ServiceResult<TResponse>> SendAsync<TResponse>(HttpMethod method, string path, object? payload,
        string operation, CancellationToken cancellationToken, Action<HttpRequestMessage>? prepare = null) =>
        _sender.SendAsync<TResponse>(method, path, payload, operation, cancellationToken, prepare);
}
