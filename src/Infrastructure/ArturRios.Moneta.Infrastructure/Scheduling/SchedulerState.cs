namespace ArturRios.Moneta.Infrastructure.Scheduling;

/// <summary>When the scheduler last completed a pass, for the detailed health check (§5).</summary>
public sealed class SchedulerState(TimeProvider clock)
{
    private long _lastRunTicks = -1;

    /// <summary>When the server started, which stands for the last pass until the first ends.</summary>
    public DateTimeOffset StartedAt { get; } = clock.GetUtcNow();

    /// <summary>When the last pass ended, or <see langword="null" /> before the first.</summary>
    public DateTimeOffset? LastRunAt
    {
        get
        {
            var ticks = Interlocked.Read(ref _lastRunTicks);

            return ticks < 0 ? null : new DateTimeOffset(ticks, TimeSpan.Zero);
        }
    }

    public void RecordRun() => Interlocked.Exchange(ref _lastRunTicks, clock.GetUtcNow().UtcTicks);
}
