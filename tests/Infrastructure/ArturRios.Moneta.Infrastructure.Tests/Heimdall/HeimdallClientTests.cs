using System.Net;
using ArturRios.Moneta.Infrastructure.Heimdall;
using ArturRios.Moneta.Infrastructure.Tests.Support;
using ArturRios.Moneta.Shared.Health;
using ArturRios.Util.Test.Attributes;

namespace ArturRios.Moneta.Infrastructure.Tests.Heimdall;

public class HeimdallClientTests
{
    private static HeimdallClient Client(StubHandler handler) =>
        new(handler.Client("http://heimdall.test/base/"), TestSettings.Read(TestSettings.Valid()).Heimdall,
            TestSettings.Read(TestSettings.Valid()).OutboundHttp, new HeimdallApplicationTokens(TimeProvider.System),
            new RecordingLogger<HeimdallClient>());

    [UnitTheory]
    [InlineData(HttpStatusCode.OK, HealthStatuses.Healthy)]
    [InlineData(HttpStatusCode.ServiceUnavailable, HealthStatuses.Degraded)]
    [InlineData(HttpStatusCode.InternalServerError, HealthStatuses.Unhealthy)]
    [InlineData(HttpStatusCode.Found, HealthStatuses.Unhealthy)]
    public async Task GivenHeimdallsReadinessAnswer_WhenChecked_ThenItIsReadAsAHealthStatus(HttpStatusCode status,
        string expected)
    {
        // Arrange
        var handler = StubHandler.Answering(status);

        // Act
        var health = await Client(handler).CheckReadinessAsync(CancellationToken.None);

        // Assert
        Assert.Equal(expected, health);
        Assert.Equal(new Uri("http://heimdall.test/base/healthcheck/ready"), handler.Requests[0].RequestUri);
    }

    [UnitFact]
    public async Task GivenHeimdallUnreachable_WhenChecked_ThenItIsUnhealthy()
    {
        // Act
        var health = await Client(StubHandler.Throwing(new HttpRequestException())).CheckReadinessAsync(
            CancellationToken.None);

        // Assert
        Assert.Equal(HealthStatuses.Unhealthy, health);
    }
}
