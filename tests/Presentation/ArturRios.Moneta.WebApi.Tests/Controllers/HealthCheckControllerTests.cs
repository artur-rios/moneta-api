using System.Net;
using ArturRios.Moneta.WebApi.Tests.Support;
using ArturRios.Util.Test.Attributes;

namespace ArturRios.Moneta.WebApi.Tests.Controllers;

public class HealthCheckControllerTests(FunctionalFixture fixture) : FunctionalTest(fixture)
{
    [FunctionalFact]
    public async Task GivenTheDatabaseAndTheKeyWork_WhenTheHealthCheckIsAsked_ThenItAnswersTheContractExactly()
    {
        // Arrange
        var server = StartServer();

        // Act
        var response = await server.Client.GetAsync("/healthcheck", Token);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("""{"status":"Healthy","checks":{"database":"Healthy","secrets":"Healthy"}}""",
            await response.Content.ReadAsStringAsync(Token));
    }

    [FunctionalFact]
    public async Task GivenTheDatabaseUnreachableAndHeimdallDown_WhenTheHealthCheckIsAsked_ThenItIsUnhealthyOnTheDatabaseAlone()
    {
        // Arrange
        Env.Set("MONETA_DATA_CONNECTIONSTRING",
            "Host=127.0.0.1;Port=1;Database=moneta;Username=moneta;Password=functional-unreachable;Timeout=1");
        Fixture.Heimdall.Status = 500;
        var server = StartServer();

        // Act
        var response = await server.Client.GetAsync("/healthcheck", Token);

        // Assert
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("""{"status":"Unhealthy","checks":{"database":"Unhealthy","secrets":"Healthy"}}""",
            await response.Content.ReadAsStringAsync(Token));
        Assert.Empty(Fixture.Heimdall.Requests);
    }
}
