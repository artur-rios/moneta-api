using System.Net;
using System.Text.Json;
using ArturRios.Moneta.WebApi.Tests.Support;
using ArturRios.Util.Test.Attributes;

namespace ArturRios.Moneta.WebApi.Tests.Documentation;

public class OpenApiDocumentTests(FunctionalFixture fixture) : FunctionalTest(fixture)
{
    private static JsonDocument Committed() =>
        JsonDocument.Parse(File.ReadAllText(Path.Combine(Repository.Root, "docs", "openapi", "moneta.json")));

    [UnitFact]
    public void GivenTheCommittedDocument_WhenRead_ThenItIsOpenApi31WithBothSchemes()
    {
        // Arrange
        using var document = Committed();
        var root = document.RootElement;

        // Assert
        Assert.StartsWith("3.1", root.GetProperty("openapi").GetString());
        var schemes = root.GetProperty("components").GetProperty("securitySchemes");
        Assert.True(schemes.TryGetProperty("ApiKey", out _));
        Assert.True(schemes.TryGetProperty("UiToken", out _));
    }

    [UnitTheory]
    [InlineData("/healthcheck")]
    [InlineData("/api/about")]
    public void GivenTheCommittedDocument_WhenAnAnonymousOperationIsRead_ThenItNeedsNoToken(string path)
    {
        // Arrange
        using var document = Committed();

        // Act
        var operation = document.RootElement.GetProperty("paths").GetProperty(path).GetProperty("get");

        // Assert
        Assert.Equal(0, operation.GetProperty("security").GetArrayLength());
    }

    [FunctionalFact]
    public async Task GivenALocalServer_WhenItsDocumentIsAsked_ThenItDescribesTheSamePathsAsTheCommittedOne()
    {
        // Arrange
        var server = StartServer();
        using var committed = Committed();

        // Act
        var response = await server.Client.GetAsync("/swagger/v1/swagger.json", Token);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var served = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Token));
        Assert.Equal(
            Paths(committed),
            Paths(served));
    }

    private static string[] Paths(JsonDocument document) =>
        [.. document.RootElement.GetProperty("paths").EnumerateObject().Select(path => path.Name).Order()];
}
