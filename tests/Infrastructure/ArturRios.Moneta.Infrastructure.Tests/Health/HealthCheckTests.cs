using ArturRios.Moneta.Infrastructure.Configuration;
using ArturRios.Moneta.Infrastructure.Health;
using ArturRios.Moneta.Infrastructure.Scheduling;
using ArturRios.Moneta.Infrastructure.Secrets;
using ArturRios.Moneta.Infrastructure.Tests.Support;
using ArturRios.Moneta.Shared.Email;
using ArturRios.Moneta.Shared.Health;
using ArturRios.Moneta.Shared.Identity;
using ArturRios.Util.Test.Attributes;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace ArturRios.Moneta.Infrastructure.Tests.Health;

public class HealthCheckTests
{
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 12, 12, 12, 0, 0, TimeSpan.Zero));

    [UnitFact]
    public async Task GivenTheConfiguredKey_WhenSecretsAreChecked_ThenTheyAreHealthyAndRequired()
    {
        // Arrange
        var check = new SecretsHealthCheck(new AesGcmSecretProtector(TestSettings.Read(TestSettings.Valid()).Secrets));

        // Act
        var status = await check.CheckAsync(CancellationToken.None);

        // Assert
        Assert.Equal(HealthStatuses.Healthy, status);
        Assert.Equal("secrets", check.Name);
        Assert.Equal(HealthCheckKind.Required, check.Kind);
    }

    [UnitTheory]
    [InlineData(HealthStatuses.Healthy)]
    [InlineData(HealthStatuses.Degraded)]
    [InlineData(HealthStatuses.Unhealthy)]
    public async Task GivenHeimdallsReadiness_WhenChecked_ThenItIsReportedAsOptional(string readiness)
    {
        // Arrange
        var heimdall = new Mock<IHeimdallClient>();
        heimdall.Setup(client => client.CheckReadinessAsync(It.IsAny<CancellationToken>())).ReturnsAsync(readiness);
        var check = new HeimdallHealthCheck(heimdall.Object);

        // Act
        var status = await check.CheckAsync(CancellationToken.None);

        // Assert
        Assert.Equal(readiness, status);
        Assert.Equal("heimdall", check.Name);
        Assert.Equal(HealthCheckKind.Optional, check.Kind);
    }

    [UnitFact]
    public async Task GivenHermesHealth_WhenChecked_ThenItIsReportedAsOptional()
    {
        // Arrange
        var hermes = new Mock<IHermesClient>();
        hermes.Setup(client => client.CheckReadinessAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(HealthStatuses.Unhealthy);
        var check = new HermesHealthCheck(hermes.Object);

        // Act
        var status = await check.CheckAsync(CancellationToken.None);

        // Assert
        Assert.Equal(HealthStatuses.Unhealthy, status);
        Assert.Equal("hermes", check.Name);
        Assert.Equal(HealthCheckKind.Optional, check.Kind);
    }

    private SchedulerHealthCheck Scheduler(SchedulerState state, bool enabled = true) =>
        new(new SchedulerSettings(enabled, TimeSpan.FromSeconds(60)), state, _clock);

    [UnitTheory]
    [InlineData(299, HealthStatuses.Healthy)]
    [InlineData(300, HealthStatuses.Healthy)]
    [InlineData(301, HealthStatuses.Unhealthy)]
    public async Task GivenTheLastPass_WhenTheSchedulerIsChecked_ThenFiveIntervalsWithoutOneIsUnhealthy(int secondsSince,
        string expected)
    {
        // Arrange
        var state = new SchedulerState(_clock);
        state.RecordRun();
        _clock.Advance(TimeSpan.FromSeconds(secondsSince));

        // Act
        var status = await Scheduler(state).CheckAsync(CancellationToken.None);

        // Assert
        Assert.Equal(expected, status);
    }

    [UnitTheory]
    [InlineData(120, HealthStatuses.Healthy)]
    [InlineData(301, HealthStatuses.Unhealthy)]
    public async Task GivenNoPassYet_WhenTheSchedulerIsChecked_ThenTheStartCountsAsTheLastPass(int secondsSince,
        string expected)
    {
        // Arrange
        var state = new SchedulerState(_clock);
        _clock.Advance(TimeSpan.FromSeconds(secondsSince));

        // Act
        var status = await Scheduler(state).CheckAsync(CancellationToken.None);

        // Assert
        Assert.Equal(expected, status);
    }

    [UnitFact]
    public async Task GivenTheSchedulerOff_WhenChecked_ThenItIsHealthyAsAnInternalCheck()
    {
        // Arrange
        var state = new SchedulerState(_clock);
        _clock.Advance(TimeSpan.FromHours(1));
        var check = Scheduler(state, enabled: false);

        // Act
        var status = await check.CheckAsync(CancellationToken.None);

        // Assert
        Assert.Equal(HealthStatuses.Healthy, status);
        Assert.Equal("scheduler", check.Name);
        Assert.Equal(HealthCheckKind.Internal, check.Kind);
    }
}
