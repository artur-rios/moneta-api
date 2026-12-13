using ArturRios.Moneta.Data.Configuration;
using ArturRios.Moneta.Infrastructure.Configuration;
using ArturRios.Moneta.Infrastructure.Scheduling;
using ArturRios.Moneta.Infrastructure.Secrets;
using ArturRios.Moneta.Shared.Email;
using ArturRios.Moneta.Shared.Health;
using ArturRios.Moneta.Shared.Identity;

namespace ArturRios.Moneta.Infrastructure.Health;

/// <summary>Whether the database answers. Required: the API cannot work without it.</summary>
public sealed class DatabaseHealthCheck(AppDbContext context) : IServiceHealthCheck
{
    public string Name => "database";

    public HealthCheckKind Kind => HealthCheckKind.Required;

    public async Task<string> CheckAsync(CancellationToken cancellationToken) =>
        await context.Database.CanConnectAsync(cancellationToken) ? HealthStatuses.Healthy : HealthStatuses.Unhealthy;
}

/// <summary>Whether the master key encrypts and decrypts a test value. Required: no secret can be read without it.</summary>
public sealed class SecretsHealthCheck(AesGcmSecretProtector protector) : IServiceHealthCheck
{
    public string Name => "secrets";

    public HealthCheckKind Kind => HealthCheckKind.Required;

    public Task<string> CheckAsync(CancellationToken cancellationToken) =>
        Task.FromResult(protector.SelfCheck() ? HealthStatuses.Healthy : HealthStatuses.Unhealthy);
}

/// <summary>Heimdall's readiness. Optional: without it, invitations wait; payments go on.</summary>
public sealed class HeimdallHealthCheck(IHeimdallClient heimdall) : IServiceHealthCheck
{
    public string Name => "heimdall";

    public HealthCheckKind Kind => HealthCheckKind.Optional;

    public Task<string> CheckAsync(CancellationToken cancellationToken) => heimdall.CheckReadinessAsync(cancellationToken);
}

/// <summary>Hermes' health. Optional: without it, e-mails wait and are retried; payments go on.</summary>
public sealed class HermesHealthCheck(IHermesClient hermes) : IServiceHealthCheck
{
    public string Name => "hermes";

    public HealthCheckKind Kind => HealthCheckKind.Optional;

    public Task<string> CheckAsync(CancellationToken cancellationToken) => hermes.CheckReadinessAsync(cancellationToken);
}

/// <summary>
///     The scheduler's last pass (§5.2): unhealthy when none has ended for five intervals, counting from the start
///     before the first. Healthy when the scheduler is off, since no pass is expected. Internal: renewals and
///     deliveries stop without it, so a stalled scheduler makes the API unhealthy.
/// </summary>
public sealed class SchedulerHealthCheck(SchedulerSettings settings, SchedulerState state, TimeProvider clock)
    : IServiceHealthCheck
{
    public const int IntervalsBeforeUnhealthy = 5;

    public string Name => "scheduler";

    public HealthCheckKind Kind => HealthCheckKind.Internal;

    public Task<string> CheckAsync(CancellationToken cancellationToken)
    {
        if (!settings.Enabled)
        {
            return Task.FromResult(HealthStatuses.Healthy);
        }

        var since = clock.GetUtcNow() - (state.LastRunAt ?? state.StartedAt);

        return Task.FromResult(since > settings.Interval * IntervalsBeforeUnhealthy
            ? HealthStatuses.Unhealthy
            : HealthStatuses.Healthy);
    }
}
