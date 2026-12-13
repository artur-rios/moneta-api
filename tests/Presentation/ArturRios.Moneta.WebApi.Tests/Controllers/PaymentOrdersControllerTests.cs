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
using ArturRios.Moneta.Shared.Payments;
using ArturRios.Moneta.WebApi.Tests.Support;
using ArturRios.Util.Test.Attributes;
using ArturRios.Util.Test.Functional;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace ArturRios.Moneta.WebApi.Tests.Controllers;

public class PaymentOrdersControllerTests(FunctionalFixture fixture) : FunctionalTest(fixture)
{
    private readonly Guid _person = Guid.NewGuid();

    /// <summary>"fake" serves BRL and USD; "other" BRL only.</summary>
    private WebApiHost<Program> FakeCompaniesServer() => StartServer(options => options.ConfigureServices = services =>
    {
        services.RemoveAll<IPaymentGatewayFactory>();
        services.AddSingleton<IPaymentGatewayFactory>(new FakePaymentGatewayFactory("fake"));
        services.AddSingleton<IPaymentGatewayFactory>(new FakePaymentGatewayFactory("other", ["BRL"]));
    });

    private async Task<Seller> SellerAsync(WebApiHost<Program> server, MemberRole role = MemberRole.Owner)
    {
        var seller = Seller.Create($"Order {Guid.NewGuid():N}"[..24], "BR", DateTimeOffset.UtcNow);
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

    private async Task<Guid> ConnectAsync(WebApiHost<Program> server, Seller seller, string company)
    {
        var response = await server.Client.SendAsync(Request(HttpMethod.Post,
            $"/api/sellers/{seller.PublicId}/payment-accounts",
            new
            {
                company,
                credentials = new Dictionary<string, string>
                {
                    [FakePaymentGatewayFactory.AccountField] = $"acct_{Guid.NewGuid():N}"
                }
            }), Token);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        return (await JsonAsync(response)).GetProperty("data").GetProperty("id").GetGuid();
    }

    private Task<HttpResponseMessage> PutAsync(WebApiHost<Program> server, Seller seller, string currency,
        params Guid[] accounts) =>
        server.Client.SendAsync(Request(HttpMethod.Put, $"/api/sellers/{seller.PublicId}/payment-orders",
            new { orders = new[] { new { method = "Card", currency, accounts } } }), Token);

    private async Task<Dictionary<string, string[]>> ReadAsync(WebApiHost<Program> server, Seller seller)
    {
        var response = await server.Client.SendAsync(
            Request(HttpMethod.Get, $"/api/sellers/{seller.PublicId}/payment-orders"), Token);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        return (await JsonAsync(response)).GetProperty("data").GetProperty("orders").EnumerateArray()
            .ToDictionary(order => $"{order.GetProperty("method").GetString()} {order.GetProperty("currency").GetString()}",
                order => order.GetProperty("accounts").EnumerateArray()
                    .Select(account => account.GetProperty("company").GetString()!).ToArray());
    }

    private static async Task<JsonElement> JsonAsync(HttpResponseMessage response) =>
        await response.Content.ReadFromJsonAsync<JsonElement>(Token);

    private static string[] Errors(JsonElement envelope) =>
        [.. envelope.GetProperty("errors").EnumerateArray().Select(error => error.GetString()!)];

    [FunctionalFact]
    public async Task GivenTwoAccounts_WhenTheOwnerPutsTheNewerFirstInBrl_ThenItIsSavedReadBackAndRecordedOnce()
    {
        // Given
        var server = FakeCompaniesServer();
        var seller = await SellerAsync(server);
        var fake = await ConnectAsync(server, seller, "fake");
        var other = await ConnectAsync(server, seller, "other");
        Assert.Equal(new Dictionary<string, string[]> { ["Card BRL"] = ["fake", "other"], ["Card USD"] = ["fake"] },
            await ReadAsync(server, seller));

        // When
        var saved = await PutAsync(server, seller, "BRL", other, fake);
        var again = await PutAsync(server, seller, "BRL", other, fake);

        // Then
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        Assert.Equal(new Dictionary<string, string[]> { ["Card BRL"] = ["other", "fake"], ["Card USD"] = ["fake"] },
            await ReadAsync(server, seller));
        var entries = await QueryDatabaseAsync(server, context => context.PaymentOrderEntries
            .Where(x => x.SellerId == seller.Id && x.Currency == "BRL").OrderBy(x => x.Position)
            .Select(x => new { x.PaymentAccount.PublicId, x.Position }).ToListAsync(Token));
        Assert.Equal([(other, 1), (fake, 2)], entries.Select(x => (x.PublicId, x.Position)));
        var change = await QueryDatabaseAsync(server, context => context.ChangeEntries.SingleAsync(
            x => x.SellerId == seller.Id && x.RecordId == seller.PublicId, Token));
        Assert.Equal((ChangeRecordKind.PaymentAccount, _person), (change.RecordKind, change.Actor));
        Assert.Contains("other", change.After);
    }

    [FunctionalFact]
    public async Task GivenAnAdmin_WhenTheyReadAndChangeTheOrders_ThenTheyReadThemButAreRefusedTheChange()
    {
        // Given
        var server = FakeCompaniesServer();
        var seller = await SellerAsync(server, MemberRole.Admin);

        // When
        var orders = await ReadAsync(server, seller);
        var put = await PutAsync(server, seller, "BRL");

        // Then
        Assert.Equal(new Dictionary<string, string[]> { ["Card BRL"] = [], ["Card USD"] = [] }, orders);
        Assert.Equal(HttpStatusCode.Forbidden, put.StatusCode);
    }

    [FunctionalFact]
    public async Task GivenAnAccountThatTakesBrlOnly_WhenTheOwnerPutsItInTheUsdOrder_ThenItIsABadRequestNamingIt()
    {
        // Given
        var server = FakeCompaniesServer();
        var seller = await SellerAsync(server);
        var fake = await ConnectAsync(server, seller, "fake");
        var other = await ConnectAsync(server, seller, "other");

        // When
        var put = await PutAsync(server, seller, "USD", other, fake);

        // Then
        Assert.Equal(HttpStatusCode.BadRequest, put.StatusCode);
        Assert.Equal([PaymentOrderMessages.AccountCannotServe(PaymentMethodKind.Card, "USD", "other")],
            Errors(await JsonAsync(put)));
    }

    [FunctionalFact]
    public async Task GivenAnAccountConnectedAfterTheOrderWasChecked_WhenItIsSaved_ThenItIsStaleAndNothingChanges()
    {
        // Given
        var server = FakeCompaniesServer();
        var seller = await SellerAsync(server);
        var fake = await ConnectAsync(server, seller, "fake");
        await ConnectAsync(server, seller, "other");

        // When
        PaymentOrderReplacement result;

        await using (var scope = server.Services.CreateAsyncScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var tracked = await context.Sellers.SingleAsync(x => x.Id == seller.Id, Token);
            result = await scope.ServiceProvider.GetRequiredService<IPaymentOrders>().ReplaceAsync(tracked,
                [new PaymentOrderChange(PaymentMethodKind.Card, "BRL", [fake])], _person, DateTimeOffset.UtcNow,
                Token);
        }

        // Then
        Assert.Equal(PaymentOrderReplacement.Stale, result);
        Assert.Equal(new Dictionary<string, string[]> { ["Card BRL"] = ["fake", "other"], ["Card USD"] = ["fake"] },
            await ReadAsync(server, seller));
    }
}
