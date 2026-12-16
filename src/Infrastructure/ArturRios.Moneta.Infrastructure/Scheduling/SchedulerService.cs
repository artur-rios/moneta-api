using ArturRios.Moneta.Infrastructure.Configuration;
using Microsoft.Extensions.Hosting;

namespace ArturRios.Moneta.Infrastructure.Scheduling;

/// <summary>
///     The hosted scheduler (IR-09): a pass every <see cref="SchedulerSettings.Interval" />, one at a time, while
///     <see cref="SchedulerSettings.Enabled" />. A slow pass delays the next rather than overlapping it.
/// </summary>
public sealed class SchedulerService(SchedulerPass pass, SchedulerSettings settings, TimeProvider clock)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!settings.Enabled)
        {
            return;
        }

        using var timer = new PeriodicTimer(settings.Interval, clock);

        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                await pass.RunAsync(stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Stopping.
        }
    }
}
