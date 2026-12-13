namespace ArturRios.Moneta.Shared.Scheduling;

/// <summary>
///     One kind of scheduled work (IR-09): renewals, Pix charges ahead of a renewal, retries, webhook deliveries, and
///     the like. The scheduler runs every registered job once a pass, each in its own scope.
/// </summary>
/// <remarks>
///     A job claims its due rows with <c>FOR UPDATE SKIP LOCKED</c> in a short transaction, so several instances never
///     process the same row twice, and works through them a batch at a time.
/// </remarks>
public interface IScheduledJob
{
    /// <summary>A fixed name, for the log and the metrics.</summary>
    string Name { get; }

    Task RunAsync(CancellationToken cancellationToken);
}
