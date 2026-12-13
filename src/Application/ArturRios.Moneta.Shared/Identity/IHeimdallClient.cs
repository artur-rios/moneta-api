namespace ArturRios.Moneta.Shared.Identity;

/// <summary>
///     Heimdall, through one typed client (IR-06). The identity use cases add the calls they make; every one is bounded
///     in size and time, follows no redirect, never logs a body, and fails closed.
/// </summary>
public interface IHeimdallClient
{
    /// <summary>Heimdall's readiness, as a <c>HealthStatuses</c> value, for the detailed health check.</summary>
    Task<string> CheckReadinessAsync(CancellationToken cancellationToken);
}
