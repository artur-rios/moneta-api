using System.Net;
using System.Net.Http.Headers;
using ArturRios.Moneta.WebApi.Tests.Support;
using ArturRios.Util.Test.Attributes;

namespace ArturRios.Moneta.WebApi.Tests.Security;

public class AuthenticationTests(FunctionalFixture fixture) : FunctionalTest(fixture)
{
    [FunctionalTheory]
    [InlineData("/api/v1/checkouts")]
    [InlineData("/api/sellers")]
    public async Task GivenNoToken_WhenAnAuthenticatedSurfaceIsCalled_ThenItIsRefusedAs401(string path)
    {
        // Arrange
        var server = StartServer();

        // Act
        var response = await server.Client.GetAsync(path, Token);

        // Assert
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [FunctionalFact]
    public async Task GivenATokenNoValidatorAccepts_WhenTheUiApiIsCalled_ThenItIsRefusedAs401()
    {
        // Arrange
        var server = StartServer();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/sellers");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "not-a-token-anyone-issued");

        // Act
        var response = await server.Client.SendAsync(request, Token);

        // Assert
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [FunctionalTheory]
    [InlineData("/healthcheck")]
    [InlineData("/api/about")]
    public async Task GivenNoToken_WhenAnAnonymousEndpointIsCalled_ThenItAnswers(string path)
    {
        // Arrange
        var server = StartServer();

        // Act
        var response = await server.Client.GetAsync(path, Token);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }
}
