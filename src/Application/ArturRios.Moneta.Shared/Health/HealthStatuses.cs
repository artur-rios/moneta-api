namespace ArturRios.Moneta.Shared.Health;

/// <summary>The statuses of the health contract (Operations &amp; Infrastructure Document §5).</summary>
public static class HealthStatuses
{
    public const string Healthy = "Healthy";
    public const string Degraded = "Degraded";
    public const string Unhealthy = "Unhealthy";
}
