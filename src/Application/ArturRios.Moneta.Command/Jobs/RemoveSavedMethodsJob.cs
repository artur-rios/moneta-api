using ArturRios.Moneta.Command.Handlers;
using ArturRios.Moneta.Shared.Scheduling;
using Microsoft.Extensions.Logging;

namespace ArturRios.Moneta.Command.Jobs;

/// <summary>
///     UC-32 AF-02: removes at their companies the methods customers removed while the company could not be reached,
///     each again once <see cref="RetryDelay" /> has passed since its last try.
/// </summary>
public sealed class RemoveSavedMethodsJob(
    MethodRemovals removals,
    TimeProvider clock,
    ILogger<RemoveSavedMethodsJob> logger)
    : IScheduledJob
{
    public const int BatchSize = 50;

    /// <summary>How long a company that could not be reached is left before it is asked again.</summary>
    public static readonly TimeSpan RetryDelay = TimeSpan.FromMinutes(15);

    public string Name => "remove-saved-methods";

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        var due = await removals.DueAsync(clock.GetUtcNow() - RetryDelay, BatchSize, cancellationToken);
        var removed = 0;

        foreach (var method in due)
        {
            if (await removals.RemoveAtCompanyAsync(method))
            {
                removed++;
            }
        }

        if (due.Count > 0)
        {
            logger.LogInformation("Removed {Removed} of {Count} saved methods at their companies", removed, due.Count);
        }
    }
}
