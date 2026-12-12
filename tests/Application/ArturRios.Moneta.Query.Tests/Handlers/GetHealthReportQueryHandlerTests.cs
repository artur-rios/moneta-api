using ArturRios.Moneta.Query.Handlers;
using ArturRios.Moneta.Query.Input;
using ArturRios.Moneta.Shared.Health;
using ArturRios.Util.Test.Attributes;
using Microsoft.Extensions.Logging.Abstractions;

namespace ArturRios.Moneta.Query.Tests.Handlers;

public class GetHealthReportQueryHandlerTests
{
    private const HealthCheckKind Required = HealthCheckKind.Required;
    private const HealthCheckKind Internal = HealthCheckKind.Internal;
    private const HealthCheckKind Optional = HealthCheckKind.Optional;

    private sealed class StubCheck(string name, HealthCheckKind kind, Func<CancellationToken, Task<string>> check)
        : IServiceHealthCheck
    {
        public StubCheck(string name, HealthCheckKind kind, string status)
            : this(name, kind, _ => Task.FromResult(status))
        {
        }

        public string Name => name;

        public HealthCheckKind Kind => kind;

        public Task<string> CheckAsync(CancellationToken cancellationToken) => check(cancellationToken);
    }

    private static GetHealthReportQueryHandler Handler(params IServiceHealthCheck[] checks) =>
        new(checks, TimeProvider.System, NullLogger<GetHealthReportQueryHandler>.Instance);

    [UnitFact]
    public async Task GivenEveryCheckHealthy_WhenTheFullReportIsAsked_ThenTheServerIsHealthyAndEveryCheckListedInOrder()
    {
        // Arrange
        var handler = Handler(
            new StubCheck("database", Required, HealthStatuses.Healthy),
            new StubCheck("secrets", Required, HealthStatuses.Healthy),
            new StubCheck("heimdall", Optional, HealthStatuses.Healthy));

        // Act
        var output = await handler.HandleAsync(new GetHealthReportQuery { IncludeInternal = true });

        // Assert
        Assert.Equal(HealthStatuses.Healthy, output.Data!.Status);
        Assert.Equal(["database", "secrets", "heimdall"], output.Data.Checks.Select(check => check.Name));
        Assert.All(output.Data.Checks, check => Assert.True(check.Duration >= TimeSpan.Zero));
    }

    [UnitFact]
    public async Task GivenOptionalChecks_WhenThePublicReportIsAsked_ThenOnlyTheRequiredOnesRun()
    {
        // Arrange
        var ran = false;
        var handler = Handler(
            new StubCheck("database", Required, HealthStatuses.Healthy),
            new StubCheck("heimdall", Optional, _ =>
            {
                ran = true;

                return Task.FromResult(HealthStatuses.Unhealthy);
            }));

        // Act
        var output = await handler.HandleAsync(new GetHealthReportQuery { IncludeInternal = false });

        // Assert
        Assert.False(ran);
        Assert.Equal(HealthStatuses.Healthy, output.Data!.Status);
        Assert.Equal("database", Assert.Single(output.Data.Checks).Name);
    }

    [UnitFact]
    public async Task GivenHeimdallDown_WhenTheFullReportIsAsked_ThenTheServerIsDegradedNotUnhealthy()
    {
        // Arrange
        var handler = Handler(
            new StubCheck("database", Required, HealthStatuses.Healthy),
            new StubCheck("heimdall", Optional, HealthStatuses.Unhealthy));

        // Act
        var output = await handler.HandleAsync(new GetHealthReportQuery { IncludeInternal = true });

        // Assert
        Assert.Equal(HealthStatuses.Degraded, output.Data!.Status);
    }

    [UnitFact]
    public async Task GivenARequiredCheckFailing_WhenTheReportIsAsked_ThenTheServerIsUnhealthy()
    {
        // Arrange
        var handler = Handler(
            new StubCheck("database", Required, HealthStatuses.Unhealthy),
            new StubCheck("secrets", Required, HealthStatuses.Healthy));

        // Act
        var output = await handler.HandleAsync(new GetHealthReportQuery());

        // Assert
        Assert.Equal(HealthStatuses.Unhealthy, output.Data!.Status);
    }

    [UnitFact]
    public async Task GivenACheckThatThrows_WhenTheReportIsAsked_ThenThatCheckIsUnhealthy()
    {
        // Arrange
        var handler = Handler(new StubCheck("database", Required,
            _ => throw new InvalidOperationException("connection refused")));

        // Act
        var output = await handler.HandleAsync(new GetHealthReportQuery());

        // Assert
        Assert.Equal(HealthStatuses.Unhealthy, Assert.Single(output.Data!.Checks).Status);
        Assert.Equal(HealthStatuses.Unhealthy, output.Data.Status);
    }

    [UnitFact]
    public async Task GivenACheckThatNeverAnswersAndIgnoresCancellation_WhenTheReportIsAsked_ThenItEndsAtTheDeadlineAsUnhealthy()
    {
        // Arrange
        var never = new TaskCompletionSource<string>();
        var handler = Handler(
            new StubCheck("heimdall", Optional, _ => never.Task),
            new StubCheck("database", Required, HealthStatuses.Healthy));

        // Act
        var output = await handler.HandleAsync(new GetHealthReportQuery { IncludeInternal = true },
            TestContext.Current.CancellationToken);

        // Assert
        var heimdall = output.Data!.Checks.Single(check => check.Name == "heimdall");
        Assert.Equal(HealthStatuses.Unhealthy, heimdall.Status);
        Assert.True(heimdall.Duration >= GetHealthReportQueryHandler.CheckTimeout - TimeSpan.FromMilliseconds(100));
        Assert.Equal(HealthStatuses.Degraded, output.Data.Status);
    }

    [UnitFact]
    public async Task GivenTheSchedulerStalled_WhenTheFullReportIsAsked_ThenTheServerIsUnhealthy()
    {
        // Arrange
        var handler = Handler(
            new StubCheck("database", Required, HealthStatuses.Healthy),
            new StubCheck("heimdall", Optional, HealthStatuses.Healthy),
            new StubCheck("scheduler", Internal, HealthStatuses.Unhealthy));

        // Act
        var output = await handler.HandleAsync(new GetHealthReportQuery { IncludeInternal = true });

        // Assert
        Assert.Equal(HealthStatuses.Unhealthy, output.Data!.Status);
    }

    [UnitFact]
    public async Task GivenTheSchedulerStalled_WhenThePublicReportIsAsked_ThenItIsNotRun()
    {
        // Arrange
        var handler = Handler(
            new StubCheck("database", Required, HealthStatuses.Healthy),
            new StubCheck("scheduler", Internal, HealthStatuses.Unhealthy));

        // Act
        var output = await handler.HandleAsync(new GetHealthReportQuery { IncludeInternal = false });

        // Assert
        Assert.Equal(HealthStatuses.Healthy, output.Data!.Status);
        Assert.Equal(["database"], output.Data.Checks.Select(check => check.Name));
    }

    [UnitTheory]
    [InlineData(HealthStatuses.Healthy, HealthStatuses.Healthy, HealthStatuses.Healthy, HealthStatuses.Healthy)]
    [InlineData(HealthStatuses.Healthy, HealthStatuses.Healthy, HealthStatuses.Degraded, HealthStatuses.Degraded)]
    [InlineData(HealthStatuses.Healthy, HealthStatuses.Healthy, HealthStatuses.Unhealthy, HealthStatuses.Degraded)]
    [InlineData(HealthStatuses.Healthy, HealthStatuses.Unhealthy, HealthStatuses.Healthy, HealthStatuses.Unhealthy)]
    [InlineData(HealthStatuses.Degraded, HealthStatuses.Healthy, HealthStatuses.Healthy, HealthStatuses.Unhealthy)]
    [InlineData(HealthStatuses.Unhealthy, HealthStatuses.Unhealthy, HealthStatuses.Unhealthy, HealthStatuses.Unhealthy)]
    public void GivenEachKindsStatus_WhenAggregated_ThenTheServerStatusFollowsTheContract(
        string required, string @internal, string optional, string expected)
    {
        // Arrange
        (HealthCheckKind, string)[] results = [(Required, required), (Internal, @internal), (Optional, optional)];

        // Act
        var status = GetHealthReportQueryHandler.Aggregate(results);

        // Assert
        Assert.Equal(expected, status);
    }
}
