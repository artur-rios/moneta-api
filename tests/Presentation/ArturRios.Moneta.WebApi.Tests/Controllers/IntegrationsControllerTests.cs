using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ArturRios.Moneta.Data.Configuration;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Shared.Messages;
using ArturRios.Moneta.WebApi.Tests.Support;
using ArturRios.Util.Test.Attributes;
using ArturRios.Util.Test.Functional;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ArturRios.Moneta.WebApi.Tests.Controllers;

public class IntegrationsControllerTests(FunctionalFixture fixture) : FunctionalTest(fixture)
{
    /// <summary>
    ///     An App API path no operation answers yet: an accepted key gets past authentication to a 404, a refused one
    ///     stops at a 401 (FR-AU-09).
    /// </summary>
    private const string AppApiProbe = "/api/v1/integration-key-probe";

    private readonly Guid _person = Guid.NewGuid();

    private async Task<Seller> SellerAsync(WebApiHost<Program> server, MemberRole role = MemberRole.Admin)
    {
        var now = DateTimeOffset.UtcNow;
        var seller = Seller.Create($"Shop {Guid.NewGuid():N}"[..24], "BR", now);
        Member.Create(seller, _person, "Ada", $"ada-{Guid.NewGuid():N}@example.com", role, now);

        await using var scope = server.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        context.Sellers.Add(seller);
        await context.SaveChangesAsync(Token);

        return seller;
    }

    private Task<HttpResponseMessage> SendAsync(WebApiHost<Program> server, HttpMethod method, string path,
        object? body = null)
    {
        var request = new HttpRequestMessage(method, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Fixture.IssueToken(_person));

        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        return server.Client.SendAsync(request, Token);
    }

    private static async Task<HttpStatusCode> AppApiAsync(WebApiHost<Program> server, string key)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, AppApiProbe);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);

        return (await server.Client.SendAsync(request, Token)).StatusCode;
    }

    private static async Task<JsonElement> JsonAsync(HttpResponseMessage response) =>
        await response.Content.ReadFromJsonAsync<JsonElement>(Token);

    private static string[] Errors(JsonElement envelope) =>
        [.. envelope.GetProperty("errors").EnumerateArray().Select(error => error.GetString()!)];

    private async Task<(Guid Id, string Secret)> KeyAsync(WebApiHost<Program> server, string integrations, Guid id)
    {
        var created = await SendAsync(server, HttpMethod.Post, $"{integrations}/{id}/api-keys");
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var data = (await JsonAsync(created)).GetProperty("data");

        return (data.GetProperty("key").GetProperty("id").GetGuid(), data.GetProperty("secret").GetString()!);
    }

    [FunctionalFact]
    public async Task GivenAnAdmin_WhenTheyRotateAKeyAndDeleteTheIntegration_ThenTheAppApiFollowsEachStep()
    {
        // Given
        var server = StartServer();
        var seller = await SellerAsync(server);
        var integrations = $"/api/sellers/{seller.PublicId}/integrations";

        // When
        var created = await SendAsync(server, HttpMethod.Post, integrations, new { name = " Heimdall " });
        var id = (await JsonAsync(created)).GetProperty("data").GetProperty("integration").GetProperty("id").GetGuid();
        var (firstId, first) = await KeyAsync(server, integrations, id);
        var (_, second) = await KeyAsync(server, integrations, id);
        var bothWork = (await AppApiAsync(server, first), await AppApiAsync(server, second));
        var revoked = await SendAsync(server, HttpMethod.Delete, $"{integrations}/{id}/api-keys/{firstId}");
        var afterRevoke = (await AppApiAsync(server, first), await AppApiAsync(server, second));
        var listed = (await JsonAsync(await SendAsync(server, HttpMethod.Get, integrations))).GetProperty("data");
        var deleted = await SendAsync(server, HttpMethod.Delete, $"{integrations}/{id}");
        var afterDelete = await AppApiAsync(server, second);

        // Then
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.Equal((HttpStatusCode.NotFound, HttpStatusCode.NotFound), bothWork);
        Assert.Equal(HttpStatusCode.OK, revoked.StatusCode);
        Assert.Equal((HttpStatusCode.Unauthorized, HttpStatusCode.NotFound), afterRevoke);
        var integration = Assert.Single(listed.GetProperty("integrations").EnumerateArray());
        Assert.Equal("Heimdall", integration.GetProperty("name").GetString());
        var key = Assert.Single(integration.GetProperty("keys").EnumerateArray());
        Assert.Equal(second[..ApiKey.PrefixLength], key.GetProperty("prefix").GetString());
        Assert.NotEqual(JsonValueKind.Null, key.GetProperty("lastUsedAt").ValueKind);
        Assert.DoesNotContain(second, listed.GetRawText());
        Assert.Equal(HttpStatusCode.OK, deleted.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, afterDelete);
        Assert.Empty((await JsonAsync(await SendAsync(server, HttpMethod.Get, integrations))).GetProperty("data")
            .GetProperty("integrations").EnumerateArray());
        Assert.Equal(5, await QueryDatabaseAsync(server, context => context.ChangeEntries.CountAsync(
            x => x.SellerId == seller.Id && x.RecordId == id && x.RecordKind == ChangeRecordKind.Integration, Token)));
    }

    [FunctionalFact]
    public async Task GivenANameInUse_WhenAnAdminCreatesItInAnotherCase_ThenItIsAConflict()
    {
        // Given
        var server = StartServer();
        var seller = await SellerAsync(server);
        var integrations = $"/api/sellers/{seller.PublicId}/integrations";
        await SendAsync(server, HttpMethod.Post, integrations, new { name = "Heimdall" });

        // When
        var response = await SendAsync(server, HttpMethod.Post, integrations, new { name = "HEIMDALL" });

        // Then
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal([IntegrationMessages.NameTaken], Errors(await JsonAsync(response)));
    }

    [FunctionalFact]
    public async Task GivenAViewer_WhenTheyListAndCreateIntegrations_ThenTheyListButCannotCreate()
    {
        // Given
        var server = StartServer();
        var seller = await SellerAsync(server, MemberRole.Viewer);
        var integrations = $"/api/sellers/{seller.PublicId}/integrations";

        // When
        var listed = await SendAsync(server, HttpMethod.Get, integrations);
        var created = await SendAsync(server, HttpMethod.Post, integrations, new { name = "Heimdall" });

        // Then
        Assert.Equal(HttpStatusCode.OK, listed.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, created.StatusCode);
    }

    [FunctionalFact]
    public async Task GivenAnotherSellersIntegration_WhenAnAdminCreatesAKeyForIt_ThenItIsNotFound()
    {
        // Given
        var server = StartServer();
        var mine = await SellerAsync(server);
        var other = Seller.Create($"Other {Guid.NewGuid():N}"[..24], "BR", DateTimeOffset.UtcNow);
        var theirs = Integration.Create(other, "Theirs", Guid.NewGuid(), DateTimeOffset.UtcNow);
        await using (var scope = server.Services.CreateAsyncScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            context.Sellers.Add(other);
            context.Set<Integration>().Add(theirs);
            await context.SaveChangesAsync(Token);
        }

        // When
        var response = await SendAsync(server, HttpMethod.Post,
            $"/api/sellers/{mine.PublicId}/integrations/{theirs.PublicId}/api-keys");

        // Then
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal([IntegrationMessages.NotFound], Errors(await JsonAsync(response)));
    }
}
