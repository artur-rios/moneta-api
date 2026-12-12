namespace ArturRios.Moneta.Shared.Health;

/// <summary>Where a check is reported, and what its failure means for the API (Operations &amp; Infrastructure Document §5.2).</summary>
public enum HealthCheckKind
{
    /// <summary>The public <c>/healthcheck</c>'s and the internal report's; failing makes the API unhealthy.</summary>
    Required,

    /// <summary>The internal report's only; failing makes the API unhealthy (the scheduler).</summary>
    Internal,

    /// <summary>The internal report's only; failing makes the API degraded, not unhealthy (Heimdall, Hermes).</summary>
    Optional
}

/// <summary>
///     One dependency whose health the reports include (§5). A new dependency is checked by registering another
///     implementation.
/// </summary>
public interface IServiceHealthCheck
{
    /// <summary>The name the reports give the check, such as <c>database</c>.</summary>
    string Name { get; }

    HealthCheckKind Kind { get; }

    /// <summary>
    ///     Asks the dependency how it is doing, returning one of <see cref="HealthStatuses" />. A failure to reach it may
    ///     be thrown: the report counts it as <see cref="HealthStatuses.Unhealthy" />.
    /// </summary>
    Task<string> CheckAsync(CancellationToken cancellationToken);
}
