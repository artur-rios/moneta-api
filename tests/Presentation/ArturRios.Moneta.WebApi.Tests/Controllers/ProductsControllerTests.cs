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

public class ProductsControllerTests(FunctionalFixture fixture) : FunctionalTest(fixture)
{
    private readonly Guid _person = Guid.NewGuid();

    private async Task<Seller> SellerAsync(WebApiHost<Program> server, MemberRole role = MemberRole.Admin)
    {
        var seller = Seller.Create($"Shop {Guid.NewGuid():N}"[..24], "BR", DateTimeOffset.UtcNow);
        Member.Create(seller, _person, "Ada", $"ada-{Guid.NewGuid():N}@example.com", role, DateTimeOffset.UtcNow);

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

    private static async Task<JsonElement> JsonAsync(HttpResponseMessage response) =>
        await response.Content.ReadFromJsonAsync<JsonElement>(Token);

    private static string[] Errors(JsonElement envelope) =>
        [.. envelope.GetProperty("errors").EnumerateArray().Select(error => error.GetString()!)];

    [FunctionalFact]
    public async Task GivenAnAdmin_WhenTheyCreateRenameAndArchiveAPlan_ThenEachIsSavedListedAndRecorded()
    {
        // Given
        var server = StartServer();
        var seller = await SellerAsync(server);
        var products = $"/api/sellers/{seller.PublicId}/products";

        // When
        var created = await SendAsync(server, HttpMethod.Post, products,
            new { name = "Pro plan", description = "Everything", kind = "Plan" });
        var id = (await JsonAsync(created)).GetProperty("data").GetProperty("id").GetGuid();
        var renamed = await SendAsync(server, HttpMethod.Put, $"{products}/{id}",
            new { name = "Pro plus", description = "More" });
        var rekinded = await SendAsync(server, HttpMethod.Put, $"{products}/{id}",
            new { name = "Pro plus", kind = "OneOff" });
        var archived = await SendAsync(server, HttpMethod.Post, $"{products}/{id}/archive");
        var again = await SendAsync(server, HttpMethod.Post, $"{products}/{id}/archive");

        // Then
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.Equal(HttpStatusCode.OK, renamed.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, rekinded.StatusCode);
        Assert.Equal([ProductMessages.KindUnchangeable], Errors(await JsonAsync(rekinded)));
        Assert.Equal(HttpStatusCode.OK, archived.StatusCode);
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        // The second answer is read back from PostgreSQL, which keeps microseconds.
        Assert.Equal((await JsonAsync(archived)).GetProperty("data").GetProperty("archivedAt").GetDateTimeOffset(),
            (await JsonAsync(again)).GetProperty("data").GetProperty("archivedAt").GetDateTimeOffset(),
            TimeSpan.FromMilliseconds(1));

        var listed = Assert.Single((await JsonAsync(await SendAsync(server, HttpMethod.Get, products)))
            .GetProperty("data").GetProperty("products").EnumerateArray());
        Assert.Equal(("Pro plus", "More", "Plan"), (listed.GetProperty("name").GetString(),
            listed.GetProperty("description").GetString(), listed.GetProperty("kind").GetString()));
        Assert.NotEqual(JsonValueKind.Null, listed.GetProperty("archivedAt").ValueKind);
        Assert.Equal(3, await QueryDatabaseAsync(server, context => context.ChangeEntries.CountAsync(
            x => x.SellerId == seller.Id && x.RecordId == id && x.RecordKind == ChangeRecordKind.Product, Token)));
    }

    [FunctionalFact]
    public async Task GivenAViewer_WhenTheyListAndCreateProducts_ThenTheyListButCannotCreate()
    {
        // Given
        var server = StartServer();
        var seller = await SellerAsync(server, MemberRole.Viewer);
        var products = $"/api/sellers/{seller.PublicId}/products";

        // When
        var listed = await SendAsync(server, HttpMethod.Get, products);
        var created = await SendAsync(server, HttpMethod.Post, products, new { name = "Pro", kind = "Plan" });

        // Then
        Assert.Equal(HttpStatusCode.OK, listed.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, created.StatusCode);
    }

    [FunctionalFact]
    public async Task GivenNoNameAndAnUnknownKind_WhenAnAdminCreatesAProduct_ThenItIsABadRequestNamingBoth()
    {
        // Given
        var server = StartServer();
        var seller = await SellerAsync(server);

        // When
        var response = await SendAsync(server, HttpMethod.Post, $"/api/sellers/{seller.PublicId}/products",
            new { name = "", kind = "Bundle" });

        // Then
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal([ProductMessages.NameRequired, ProductMessages.KindInvalid], Errors(await JsonAsync(response)));
    }

    [FunctionalFact]
    public async Task GivenAnUnknownProduct_WhenAnAdminArchivesIt_ThenItIsNotFound()
    {
        // Given
        var server = StartServer();
        var seller = await SellerAsync(server);

        // When
        var response = await SendAsync(server, HttpMethod.Post,
            $"/api/sellers/{seller.PublicId}/products/{Guid.NewGuid()}/archive");

        // Then
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }
}
