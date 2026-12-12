using System.Net;
using System.Text.Json;
using ArturRios.Moneta.WebApi.Tests.Support;
using ArturRios.Util.Test.Attributes;
using ArturRios.Util.Test.Functional;

namespace ArturRios.Moneta.WebApi.Tests.Metrics;

public class MetricsEndpointTests(FunctionalFixture fixture) : FunctionalTest(fixture)
{
    private const int MetricsPort = 9464;

    /// <summary>A server with metrics on, every request arriving on the metrics port, or on the public one.</summary>
    private WebApiHost<Program> StartWithMetrics(bool onMetricsPort)
    {
        Env.Set("MONETA_METRICS_PORT", MetricsPort.ToString());

        return StartServer(options => options.LocalPort = onMetricsPort ? MetricsPort : 8080);
    }

    private static async Task<JsonElement> InternalHealthAsync(WebApiHost<Program> server, HttpStatusCode expected)
    {
        var response = await server.Client.GetAsync("/internal/health", Token);

        Assert.Equal(expected, response.StatusCode);

        return JsonDocument.Parse(await response.Content.ReadAsStringAsync(Token)).RootElement;
    }

    [FunctionalFact]
    public async Task GivenMetricsOn_WhenPrometheusScrapesTheMetricsPort_ThenTheMetricsAreServed()
    {
        // Arrange
        var server = StartWithMetrics(onMetricsPort: true);
        await server.Client.GetAsync("/healthcheck", Token);

        // Act
        var response = await server.Client.GetAsync("/metrics", Token);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("target_info", await response.Content.ReadAsStringAsync(Token));
    }

    [FunctionalFact]
    public async Task GivenEveryServiceAnswering_WhenTheInternalHealthIsAsked_ThenEveryCheckIsHealthyWithItsDuration()
    {
        // Arrange
        var server = StartWithMetrics(onMetricsPort: true);

        // Act
        var report = await InternalHealthAsync(server, HttpStatusCode.OK);

        // Assert
        string[] names = ["database", "secrets", "heimdall", "hermes", "scheduler"];
        Assert.Equal("Healthy", report.GetProperty("status").GetString());
        Assert.Equal(names, report.GetProperty("checks").EnumerateObject().Select(check => check.Name));
        Assert.All(report.GetProperty("checks").EnumerateObject(), check => Assert.Equal("Healthy", check.Value.GetString()));
        Assert.Equal(names, report.GetProperty("durationsMs").EnumerateObject().Select(duration => duration.Name));
        Assert.Contains("GET /healthcheck/ready", Fixture.Heimdall.Requests);
        Assert.Contains("GET /healthcheck", Fixture.Hermes.Requests);
    }

    [FunctionalFact]
    public async Task GivenEveryServiceAnswering_WhenTheInternalHealthIsAsked_ThenItListsTheServicesAsTheStatusApiReadsThem()
    {
        // Arrange
        var server = StartWithMetrics(onMetricsPort: true);

        // Act
        var report = await InternalHealthAsync(server, HttpStatusCode.OK);

        // Assert: yggdrasil's status API reads `services`, one { name, status } per check (its status-api.md,
        // "Details and integrations"); the catalog's integrations name the heimdall and hermes entries.
        var services = report.GetProperty("services").EnumerateArray().ToList();
        Assert.Equal(["database", "secrets", "heimdall", "hermes", "scheduler"],
            services.Select(service => service.GetProperty("name").GetString()));
        Assert.All(services, service => Assert.Equal("Healthy", service.GetProperty("status").GetString()));
    }

    [FunctionalTheory]
    [InlineData("heimdall", 503, "Degraded")]
    [InlineData("heimdall", 500, "Unhealthy")]
    [InlineData("hermes", 502, "Unhealthy")]
    public async Task GivenHeimdallOrHermesFailing_WhenTheInternalHealthIsAsked_ThenTheApiIsDegradedNotUnhealthy(
        string service, int answers, string check)
    {
        // Arrange
        (service == "heimdall" ? Fixture.Heimdall : Fixture.Hermes).Status = answers;
        var server = StartWithMetrics(onMetricsPort: true);

        // Act
        var report = await InternalHealthAsync(server, HttpStatusCode.OK);

        // Assert
        Assert.Equal("Degraded", report.GetProperty("status").GetString());
        Assert.Equal(check, report.GetProperty("checks").GetProperty(service).GetString());
        Assert.Equal(check, report.GetProperty("services").EnumerateArray()
            .Single(entry => entry.GetProperty("name").GetString() == service).GetProperty("status").GetString());
    }

    [FunctionalTheory]
    [InlineData("/metrics")]
    [InlineData("/internal/health")]
    public async Task GivenMetricsOn_WhenThePrivateEndpointsAreAskedOnThePublicPort_ThenTheyAreNotServed(string path)
    {
        // Arrange
        var server = StartWithMetrics(onMetricsPort: false);

        // Act
        var response = await server.Client.GetAsync(path, Token);

        // Assert: on the public port no endpoint has these paths, and a request without a token is refused before
        // routing could say so.
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [FunctionalFact]
    public async Task GivenMetricsOn_WhenTheApiIsAskedOnTheMetricsPort_ThenNothingButThePrivateEndpointsAnswers()
    {
        // Arrange
        var server = StartWithMetrics(onMetricsPort: true);

        // Act
        var response = await server.Client.GetAsync("/healthcheck", Token);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [FunctionalFact]
    public async Task GivenMetricsOff_WhenTheInternalHealthIsAsked_ThenItIsNotServed()
    {
        // Arrange
        var server = StartServer(options => options.LocalPort = MetricsPort);

        // Act
        var response = await server.Client.GetAsync("/internal/health", Token);

        // Assert: with metrics off the port is an ordinary one, where no endpoint has this path.
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }
}
