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

public class PlatformSellersControllerTests(FunctionalFixture fixture) : FunctionalTest(fixture)
{
    private const string Path = "/api/platform/sellers";

    private readonly Guid _admin = Guid.NewGuid();

    private HttpRequestMessage Request(HttpMethod method, string path, bool admin = true)
    {
        var request = new HttpRequestMessage(method, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer",
            Fixture.IssueToken(_admin, platformAdmin: admin));

        return request;
    }

    private static async Task<JsonElement> JsonAsync(HttpResponseMessage response) =>
        await response.Content.ReadFromJsonAsync<JsonElement>(Token);

    private static async Task<Seller> SellerAsync(WebApiHost<Program> server, string name, int members = 1)
    {
        var seller = Seller.Create(name, "BR", DateTimeOffset.UtcNow);
        for (var i = 0; i < members; i++)
        {
            Member.Create(seller, Guid.NewGuid(), null, $"m{i}@example.com", MemberRole.Owner, DateTimeOffset.UtcNow);
        }

        await using var scope = server.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        context.Sellers.Add(seller);
        await context.SaveChangesAsync(Token);

        return seller;
    }

    private static async Task<(SellerState State, List<ChangeEntry> Changes)> StoredAsync(WebApiHost<Program> server,
        Guid seller)
    {
        await using var scope = server.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var stored = await context.Sellers.Include(x => x.Changes).SingleAsync(x => x.PublicId == seller, Token);

        return (stored.State, [.. stored.Changes.OrderBy(x => x.Id)]);
    }

    [FunctionalTheory]
    [InlineData("GET", Path)]
    [InlineData("POST", Path + "/7d1c8c35-2a3e-4b2f-9d7e-6a5b4c3d2e1f/suspend")]
    [InlineData("POST", Path + "/7d1c8c35-2a3e-4b2f-9d7e-6a5b4c3d2e1f/reactivate")]
    public async Task GivenNoToken_WhenCalled_ThenItIsRefusedAs401(string method, string path)
    {
        // Given
        var server = StartServer();

        // When
        var response = await server.Client.SendAsync(new HttpRequestMessage(new HttpMethod(method), path), Token);

        // Then
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [FunctionalTheory]
    [InlineData("GET", "")]
    [InlineData("POST", "/suspend")]
    public async Task GivenAMembersToken_WhenCalled_ThenItIsForbiddenAndNothingChanges(string method, string action)
    {
        // Given
        var server = StartServer();
        var seller = await SellerAsync(server, $"Forbidden {Guid.NewGuid():N}");
        var path = action == "" ? Path : $"{Path}/{seller.PublicId}{action}";

        // When
        var response = await server.Client.SendAsync(Request(new HttpMethod(method), path, admin: false), Token);

        // Then
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal(SellerState.Active, (await StoredAsync(server, seller.PublicId)).State);
    }

    [FunctionalFact]
    public async Task GivenThePlatformAdmin_WhenSellersAreListed_ThenEachShowsItsStateCreationAndMembersAndNothingInside()
    {
        // Given
        var server = StartServer();
        var seller = await SellerAsync(server, $"Listed {Guid.NewGuid():N}", members: 2);

        // When
        var response = await server.Client.SendAsync(Request(HttpMethod.Get, $"{Path}?pageSize=100"), Token);

        // Then
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var listed = (await JsonAsync(response)).GetProperty("data").EnumerateArray()
            .Single(item => item.GetProperty("id").GetGuid() == seller.PublicId);
        Assert.Equal(seller.Name, listed.GetProperty("name").GetString());
        Assert.Equal("Active", listed.GetProperty("state").GetString());
        Assert.Equal(2, listed.GetProperty("members").GetInt32());
        Assert.True(listed.TryGetProperty("createdAt", out _));
        Assert.Equal(["country", "createdAt", "id", "members", "name", "state"],
            listed.EnumerateObject().Select(property => property.Name).Order());
    }

    [FunctionalFact]
    public async Task GivenAnActiveSeller_WhenSuspendedThenReactivated_ThenEachIsAnsweredAndRecordedInItsHistory()
    {
        // Given
        var server = StartServer();
        var seller = await SellerAsync(server, $"Suspended {Guid.NewGuid():N}");

        // When
        var suspended = await server.Client.SendAsync(
            Request(HttpMethod.Post, $"{Path}/{seller.PublicId}/suspend"), Token);
        var again = await server.Client.SendAsync(
            Request(HttpMethod.Post, $"{Path}/{seller.PublicId}/suspend"), Token);
        var reactivated = await server.Client.SendAsync(
            Request(HttpMethod.Post, $"{Path}/{seller.PublicId}/reactivate"), Token);

        // Then
        Assert.Equal(HttpStatusCode.OK, suspended.StatusCode);
        Assert.Equal("Suspended", (await JsonAsync(suspended)).GetProperty("data").GetProperty("state").GetString());
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
        Assert.Equal(PlatformSellerMessages.AlreadySuspended,
            (await JsonAsync(again)).GetProperty("errors")[0].GetString());
        Assert.Equal(HttpStatusCode.OK, reactivated.StatusCode);

        var (state, changes) = await StoredAsync(server, seller.PublicId);
        Assert.Equal(SellerState.Active, state);
        Assert.Equal(2, changes.Count);
        Assert.All(changes, change =>
        {
            Assert.Equal(_admin, change.Actor);
            Assert.Equal(ChangeRecordKind.SellerState, change.RecordKind);
            Assert.Equal(seller.PublicId, change.RecordId);
        });
        Assert.Equal("""{"state": "Suspended"}""", changes[0].After);
        Assert.Equal("""{"state": "Active"}""", changes[1].After);
    }

    [FunctionalFact]
    public async Task GivenAnActiveSeller_WhenReactivated_ThenItIsAConflict()
    {
        // Given
        var server = StartServer();
        var seller = await SellerAsync(server, $"Active {Guid.NewGuid():N}");

        // When
        var response = await server.Client.SendAsync(
            Request(HttpMethod.Post, $"{Path}/{seller.PublicId}/reactivate"), Token);

        // Then
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Empty((await StoredAsync(server, seller.PublicId)).Changes);
    }

    [FunctionalFact]
    public async Task GivenNoSuchSeller_WhenSuspended_ThenItIsNotFound()
    {
        // Given
        var server = StartServer();

        // When
        var response = await server.Client.SendAsync(
            Request(HttpMethod.Post, $"{Path}/{Guid.NewGuid()}/suspend"), Token);

        // Then
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }
}
