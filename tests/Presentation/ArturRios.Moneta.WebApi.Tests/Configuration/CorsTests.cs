using System.Net;
using ArturRios.Moneta.WebApi.Tests.Support;
using ArturRios.Util.Test.Attributes;

namespace ArturRios.Moneta.WebApi.Tests.Configuration;

public class CorsTests(FunctionalFixture fixture) : FunctionalTest(fixture)
{
    private const string WebOrigin = "https://moneta.example";

    private static HttpRequestMessage Preflight(string origin)
    {
        var request = new HttpRequestMessage(HttpMethod.Options, "/api/sellers");
        request.Headers.Add("Origin", origin);
        request.Headers.Add("Access-Control-Request-Method", "POST");
        request.Headers.Add("Access-Control-Request-Headers", "authorization");

        return request;
    }

    [FunctionalFact]
    public async Task GivenMonetaUisOrigin_WhenItsBrowserAsksFirst_ThenTheRequestIsAllowed()
    {
        // Arrange
        Env.Set("MONETA_CORS_ORIGINS", WebOrigin);
        var server = StartServer();

        // Act
        var response = await server.Client.SendAsync(Preflight(WebOrigin), Token);

        // Assert
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(WebOrigin, response.Headers.GetValues("Access-Control-Allow-Origin").Single());
    }

    [FunctionalFact]
    public async Task GivenMonetaUisOrigin_WhenItCalls_ThenItMayReadHowLongA429AsksItToWait()
    {
        // Arrange
        Env.Set("MONETA_CORS_ORIGINS", WebOrigin);
        var server = StartServer();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/about");
        request.Headers.Add("Origin", WebOrigin);

        // Act
        var response = await server.Client.SendAsync(request, Token);

        // Assert
        Assert.Equal(WebOrigin, response.Headers.GetValues("Access-Control-Allow-Origin").Single());
        Assert.Contains("Retry-After", response.Headers.GetValues("Access-Control-Expose-Headers"));
    }

    [FunctionalFact]
    public async Task GivenAnotherOrigin_WhenItsBrowserAsksFirst_ThenNothingIsAllowed()
    {
        // Arrange
        Env.Set("MONETA_CORS_ORIGINS", WebOrigin);
        var server = StartServer();

        // Act
        var response = await server.Client.SendAsync(Preflight("https://elsewhere.example"), Token);

        // Assert
        Assert.False(response.Headers.Contains("Access-Control-Allow-Origin"));
    }
}
