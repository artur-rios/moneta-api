using ArturRios.Moneta.Infrastructure.Configuration;
using ArturRios.Moneta.Infrastructure.Scheduling;
using ArturRios.Moneta.Infrastructure.Tests.Support;
using ArturRios.Moneta.Shared.Scheduling;
using ArturRios.Util.Test.Attributes;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;

namespace ArturRios.Moneta.Infrastructure.Tests.Scheduling;

public class SchedulerTests
{
    private static readonly DateTimeOffset s_start = new(2026, 12, 12, 12, 0, 0, TimeSpan.Zero);

    private readonly FakeTimeProvider _clock = new(s_start);
    private readonly RecordingLogger<SchedulerPass> _logger = new();
    private readonly List<string> _runs = [];

    private sealed class RecordingJob(string name, List<string> runs, ScopeMarker scope) : IScheduledJob
    {
        public string Name => name;

        public Task RunAsync(CancellationToken cancellationToken)
        {
            lock (runs)
            {
                runs.Add($"{name}@{scope.Id}");
            }

            return Task.CompletedTask;
        }
    }

    private sealed class FailingJob : IScheduledJob
    {
        public string Name => "failing";

        public Task RunAsync(CancellationToken cancellationToken) =>
            throw new InvalidOperationException("connection string Password=never-logged");
    }

    private sealed class ScopeMarker
    {
        public Guid Id { get; } = Guid.NewGuid();
    }

    private ServiceProvider Services(bool withFailingJob = false)
    {
        var services = new ServiceCollection();
        services.AddScoped<ScopeMarker>();
        services.AddScoped<IScheduledJob>(provider =>
            new RecordingJob("renewals", _runs, provider.GetRequiredService<ScopeMarker>()));

        if (withFailingJob)
        {
            services.AddScoped<IScheduledJob, FailingJob>();
        }

        services.AddScoped<IScheduledJob>(provider =>
            new RecordingJob("deliveries", _runs, provider.GetRequiredService<ScopeMarker>()));

        return services.BuildServiceProvider();
    }

    private SchedulerPass Pass(ServiceProvider services, SchedulerState? state = null) =>
        new(services.GetRequiredService<IServiceScopeFactory>(), state ?? new SchedulerState(_clock), _logger);

    [UnitFact]
    public async Task GivenSeveralJobs_WhenAPassRuns_ThenEachRunsOnceInItsOwnScope()
    {
        // Arrange
        await using var services = Services();

        // Act
        await Pass(services).RunAsync(CancellationToken.None);

        // Assert
        Assert.Equal(["renewals", "deliveries"], _runs.Select(run => run.Split('@')[0]));
        Assert.NotEqual(_runs[0].Split('@')[1], _runs[1].Split('@')[1]);
    }

    [UnitFact]
    public async Task GivenAFailingJob_WhenAPassRuns_ThenTheOthersStillRunAndTheFailureIsLoggedWithoutItsMessage()
    {
        // Arrange
        await using var services = Services(withFailingJob: true);

        // Act
        await Pass(services).RunAsync(CancellationToken.None);

        // Assert
        Assert.Equal(["renewals", "deliveries"], _runs.Select(run => run.Split('@')[0]));
        Assert.Contains(_logger.Entries, entry => entry.Level == LogLevel.Error
                                                  && entry.Message.Contains("failing")
                                                  && entry.Message.Contains("InvalidOperationException"));
        Assert.DoesNotContain("never-logged", _logger.All);
    }

    [UnitFact]
    public async Task GivenAPass_WhenItEnds_ThenItsTimeIsRecorded()
    {
        // Arrange
        await using var services = Services();
        var state = new SchedulerState(_clock);
        _clock.Advance(TimeSpan.FromMinutes(3));

        // Act
        await Pass(services, state).RunAsync(CancellationToken.None);

        // Assert
        Assert.Equal(s_start.AddMinutes(3), state.LastRunAt);
    }

    [UnitFact]
    public async Task GivenTheSchedulerOn_WhenAnIntervalPasses_ThenAPassRuns()
    {
        // Arrange
        await using var services = Services();
        var state = new SchedulerState(_clock);
        using var scheduler = new SchedulerService(Pass(services, state),
            new SchedulerSettings(true, TimeSpan.FromSeconds(60)), _clock);

        // Act
        await scheduler.StartAsync(CancellationToken.None);
        await WaitUntil(() =>
        {
            // ExecuteAsync starts on its own thread: the timer may not exist yet when the first interval passes.
            _clock.Advance(TimeSpan.FromSeconds(60));

            return state.LastRunAt is not null;
        });
        await scheduler.StopAsync(CancellationToken.None);

        // Assert
        Assert.NotNull(state.LastRunAt);
        Assert.Contains(_runs, run => run.StartsWith("renewals@", StringComparison.Ordinal));
    }

    [UnitFact]
    public async Task GivenTheSchedulerOff_WhenIntervalsPass_ThenNoPassRuns()
    {
        // Arrange
        await using var services = Services();
        var state = new SchedulerState(_clock);
        using var scheduler = new SchedulerService(Pass(services, state),
            new SchedulerSettings(false, TimeSpan.FromSeconds(60)), _clock);

        // Act
        await scheduler.StartAsync(CancellationToken.None);
        _clock.Advance(TimeSpan.FromMinutes(10));
        await Task.Delay(50, TestContext.Current.CancellationToken);
        await scheduler.StopAsync(CancellationToken.None);

        // Assert
        Assert.Null(state.LastRunAt);
        Assert.Empty(_runs);
    }

    private static async Task WaitUntil(Func<bool> condition)
    {
        for (var attempt = 0; attempt < 200 && !condition(); attempt++)
        {
            await Task.Delay(10, TestContext.Current.CancellationToken);
        }
    }
}
