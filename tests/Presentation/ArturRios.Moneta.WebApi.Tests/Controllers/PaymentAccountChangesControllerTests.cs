using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ArturRios.Billing.Gateway;
using ArturRios.Billing.Testing;
using ArturRios.Moneta.Data.Configuration;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Shared.Messages;
using ArturRios.Moneta.WebApi.Tests.Support;
using ArturRios.Util.Test.Attributes;
using ArturRios.Util.Test.Functional;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace ArturRios.Moneta.WebApi.Tests.Controllers;

public class PaymentAccountChangesControllerTests(FunctionalFixture fixture) : FunctionalTest(fixture)
{
    private readonly Guid _person = Guid.NewGuid();
    private readonly FakePaymentGatewayFactory _fake = new("fake");

    private WebApiHost<Program> FakeCompaniesServer() => StartServer(options => options.ConfigureServices = services =>
    {
        services.RemoveAll<IPaymentGatewayFactory>();
        services.AddSingleton<IPaymentGatewayFactory>(_fake);
        services.AddSingleton<IPaymentGatewayFactory>(new FakePaymentGatewayFactory("other", ["BRL"]));
    });

    private async Task<Seller> SellerAsync(WebApiHost<Program> server, MemberRole role = MemberRole.Owner)
    {
        var seller = Seller.Create($"Change {Guid.NewGuid():N}"[..24], "BR", DateTimeOffset.UtcNow);
        Member.Create(seller, _person, "Ada", $"ada-{Guid.NewGuid():N}@example.com", role, DateTimeOffset.UtcNow);

        await using var scope = server.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        context.Sellers.Add(seller);
        await context.SaveChangesAsync(Token);

        return seller;
    }

    private HttpRequestMessage Request(HttpMethod method, string path, object? body = null)
    {
        var request = new HttpRequestMessage(method, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Fixture.IssueToken(_person));

        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        return request;
    }

    private static object Credentials(string account) =>
        new Dictionary<string, string> { [FakePaymentGatewayFactory.AccountField] = account };

    private async Task<HttpResponseMessage> ConnectAsync(WebApiHost<Program> server, Seller seller, string company) =>
        await server.Client.SendAsync(Request(HttpMethod.Post, $"/api/sellers/{seller.PublicId}/payment-accounts",
            new { company, credentials = Credentials($"acct_{Guid.NewGuid():N}") }), Token);

    private async Task<Guid> ConnectedAsync(WebApiHost<Program> server, Seller seller, string company)
    {
        var response = await ConnectAsync(server, seller, company);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        return (await JsonAsync(response)).GetProperty("data").GetProperty("id").GetGuid();
    }

    private Task<HttpResponseMessage> ReplaceAsync(WebApiHost<Program> server, Seller seller, Guid account,
        string value) =>
        server.Client.SendAsync(Request(HttpMethod.Put,
            $"/api/sellers/{seller.PublicId}/payment-accounts/{account}/credentials",
            new { credentials = Credentials(value) }), Token);

    private Task<HttpResponseMessage> RemoveAsync(WebApiHost<Program> server, Seller seller, Guid account) =>
        server.Client.SendAsync(Request(HttpMethod.Delete,
            $"/api/sellers/{seller.PublicId}/payment-accounts/{account}"), Token);

    private static async Task<JsonElement> JsonAsync(HttpResponseMessage response) =>
        await response.Content.ReadFromJsonAsync<JsonElement>(Token);

    [FunctionalFact]
    public async Task GivenAnAccount_WhenTheOwnerReplacesItsCredentials_ThenTheNewOnesAreStoredShownAndRecorded()
    {
        // Given
        var server = FakeCompaniesServer();
        var seller = await SellerAsync(server);
        var id = await ConnectedAsync(server, seller, "fake");
        var before = await QueryDatabaseAsync(server, context => context.PaymentAccounts.AsNoTracking()
            .SingleAsync(x => x.PublicId == id, Token));
        var replacement = $"acct_{Guid.NewGuid():N}";

        // When
        var response = await ReplaceAsync(server, seller, id, replacement);

        // Then
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var shown = (await JsonAsync(response)).GetProperty("data").GetProperty("credentials")[0]
            .GetProperty("shown").GetString();
        Assert.Equal(replacement, shown);
        var after = await QueryDatabaseAsync(server, context => context.PaymentAccounts.AsNoTracking()
            .SingleAsync(x => x.PublicId == id, Token));
        Assert.NotEqual(before.Credentials, after.Credentials);
        Assert.DoesNotContain(replacement, after.Credentials);
        Assert.Equal(replacement, after.CredentialHints[FakePaymentGatewayFactory.AccountField]);
        var changes = await QueryDatabaseAsync(server, context => context.ChangeEntries
            .Where(x => x.SellerId == seller.Id && x.RecordId == id).OrderBy(x => x.Id).ToListAsync(Token));
        Assert.Equal(2, changes.Count);
        Assert.Contains("replaced", changes[1].After);
        Assert.Equal(1, await QueryDatabaseAsync(server, context => context.PaymentOrderEntries
            .CountAsync(x => x.PaymentAccount.PublicId == id && x.Currency == "BRL", Token)));
    }

    [FunctionalFact]
    public async Task GivenTheCompanyRejectsTheNewCredentials_WhenTheOwnerReplaces_ThenItIsUnprocessableAndTheOldOnesKept()
    {
        // Given
        var server = FakeCompaniesServer();
        var seller = await SellerAsync(server);
        var id = await ConnectedAsync(server, seller, "fake");
        var replacement = $"acct_{Guid.NewGuid():N}";
        ((FakePaymentGateway)_fake.Create(new Dictionary<string, string>
        {
            [FakePaymentGatewayFactory.AccountField] = replacement
        }).Value!).Script(GatewayOperations.CheckCredentials, GatewayResult<bool>.Declined("invalid_api_key"));

        // When
        var response = await ReplaceAsync(server, seller, id, replacement);

        // Then
        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        var stored = await QueryDatabaseAsync(server, context => context.PaymentAccounts.AsNoTracking()
            .SingleAsync(x => x.PublicId == id, Token));
        Assert.NotEqual(replacement, stored.CredentialHints[FakePaymentGatewayFactory.AccountField]);
    }

    [FunctionalFact]
    public async Task GivenTwoAccounts_WhenTheOwnerRemovesOne_ThenItLeavesTheListAndOrdersIsKeptRemovedAndCanBeConnectedAgain()
    {
        // Given
        var server = FakeCompaniesServer();
        var seller = await SellerAsync(server);
        var fake = await ConnectedAsync(server, seller, "fake");
        var other = await ConnectedAsync(server, seller, "other");

        // When
        var removed = await RemoveAsync(server, seller, other);
        var again = await RemoveAsync(server, seller, other);

        // Then
        Assert.Equal(HttpStatusCode.OK, removed.StatusCode);
        Assert.Equal("Removed", (await JsonAsync(removed)).GetProperty("data").GetProperty("state").GetString());
        Assert.Equal(HttpStatusCode.NotFound, again.StatusCode);
        var listed = await JsonAsync(await server.Client.SendAsync(
            Request(HttpMethod.Get, $"/api/sellers/{seller.PublicId}/payment-accounts"), Token));
        Assert.Equal([fake], listed.GetProperty("data").GetProperty("accounts").EnumerateArray()
            .Select(x => x.GetProperty("id").GetGuid()));
        var kept = await QueryDatabaseAsync(server, context => context.PaymentAccounts.AsNoTracking()
            .SingleAsync(x => x.PublicId == other, Token));
        Assert.Equal(PaymentAccountState.Removed, kept.State);
        Assert.Equal(0, await QueryDatabaseAsync(server, context => context.PaymentOrderEntries
            .CountAsync(x => x.PaymentAccount.PublicId == other, Token)));
        var change = await QueryDatabaseAsync(server, context => context.ChangeEntries
            .Where(x => x.RecordId == other).OrderBy(x => x.Id).LastAsync(Token));
        Assert.Null(change.After);
        Assert.Equal(HttpStatusCode.Created, (await ConnectAsync(server, seller, "other")).StatusCode);
    }

    [FunctionalFact]
    public async Task GivenAnAdmin_WhenTheyReplaceOrRemoveAnAccount_ThenTheyAreForbidden()
    {
        // Given
        var server = FakeCompaniesServer();
        var owner = await SellerAsync(server);
        var id = await ConnectedAsync(server, owner, "fake");
        await using (var scope = server.Services.CreateAsyncScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var member = await context.Members.SingleAsync(x => x.SellerId == owner.Id, Token);
            member.Role = MemberRole.Admin;
            await context.SaveChangesAsync(Token);
        }

        // When
        var replaced = await ReplaceAsync(server, owner, id, "acct_new");
        var removed = await RemoveAsync(server, owner, id);

        // Then
        Assert.Equal(HttpStatusCode.Forbidden, replaced.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, removed.StatusCode);
        Assert.Equal([SellerAccessMessages.RoleForbids],
            (await JsonAsync(removed)).GetProperty("errors").EnumerateArray().Select(x => x.GetString()));
    }
}
