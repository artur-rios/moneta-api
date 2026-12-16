using System.Diagnostics;
using ArturRios.Moneta.Shared.Scheduling;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace ArturRios.Moneta.Infrastructure.Scheduling;

/// <summary>
///     One pass of the scheduler: every registered <see cref="IScheduledJob" /> once, in registration order, each in its
///     own scope so each has its own database context. A job that fails is logged and the pass goes on. Functional
///     tests, which turn the scheduler off, run a pass by hand.
/// </summary>
public sealed class SchedulerPass(IServiceScopeFactory scopes, SchedulerState state, ILogger<SchedulerPass> logger)
{
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        int count;

        await using (var scope = scopes.CreateAsyncScope())
        {
            count = scope.ServiceProvider.GetServices<IScheduledJob>().Count();
        }

        for (var index = 0; index < count; index++)
        {
            await using var scope = scopes.CreateAsyncScope();
            var job = scope.ServiceProvider.GetServices<IScheduledJob>().ElementAt(index);
            var started = Stopwatch.GetTimestamp();

            try
            {
                await job.RunAsync(cancellationToken);

                logger.LogDebug("Scheduled job {Job} ran in {ElapsedMs:F0} ms", job.Name,
                    Stopwatch.GetElapsedTime(started).TotalMilliseconds);
            }
            catch (Exception exception) when (!cancellationToken.IsCancellationRequested
                                              && exception is not OutOfMemoryException)
            {
                // The type alone: a message can quote a value IR-27 keeps out of the log.
                logger.LogError("Scheduled job {Job} failed after {ElapsedMs:F0} ms: {Reason}", job.Name,
                    Stopwatch.GetElapsedTime(started).TotalMilliseconds, exception.GetType().Name);
            }
        }

        state.RecordRun();
    }
}
