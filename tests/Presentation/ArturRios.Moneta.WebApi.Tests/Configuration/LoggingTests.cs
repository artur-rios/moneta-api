using System.Net.Http.Headers;
using ArturRios.Moneta.WebApi.Tests.Support;
using ArturRios.Util.Test.Attributes;
using ArturRios.Util.Test.Logging;
using Microsoft.Extensions.Logging;

namespace ArturRios.Moneta.WebApi.Tests.Configuration;

public class LoggingTests(FunctionalFixture fixture) : FunctionalTest(fixture)
{
    private const string Secret = "functional-tests-token-that-must-never-be-logged";

    [FunctionalFact]
    public async Task GivenATokenInTheHeaderAndTheQueryString_WhenTheRequestsAreLogged_ThenTheTokenIsNowhereInTheLog()
    {
        // Arrange
        var logs = new RecordingLoggerProvider();
        var server = StartServer(options => options.LoggerProviders.Add(logs));
        using var request = new HttpRequestMessage(HttpMethod.Get, $"/api/sellers?link={Secret}");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Secret);

        // Act
        await server.Client.SendAsync(request, Token);
        await server.Client.GetAsync($"/api/about?token={Secret}", Token);

        // Assert
        Assert.Contains(logs.Entries, entry => entry.Message.StartsWith("Started request with TraceId"));
        Assert.DoesNotContain(logs.Entries, entry => entry.Category.StartsWith("Microsoft.AspNetCore")
                                                     && entry.Level < LogLevel.Warning);
        Assert.All(logs.Entries, entry => Assert.DoesNotContain(Secret, entry.ToString()));
    }

    [FunctionalFact]
    public async Task GivenTheServerRunning_WhenItLogs_ThenTheLinesGoToTheDailyFileUnderTheLogPathAsJson()
    {
        // Arrange
        var directory = Path.Combine(Fixture.LogDirectory, $"run-{Guid.NewGuid():N}");
        Env.Set("MONETA_LOG_PATH", directory);

        // Act
        var server = StartServer();
        await server.Client.GetAsync("/api/about", Token);
        server.Dispose();
        await Serilog.Log.CloseAndFlushAsync();

        // Assert
        var file = Assert.Single(Directory.GetFiles(directory, "log-*.json"));
        var first = File.ReadLines(file).First();
        Assert.StartsWith("{", first);
        Assert.Contains("\"Timestamp\"", first);
    }
}
