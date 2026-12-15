using System.Net;
using System.Text.Json;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.WebApi.Tests.Support;
using ArturRios.Util.Test.Attributes;
using ArturRios.Util.Test.Functional;
using Microsoft.EntityFrameworkCore;

namespace ArturRios.Moneta.WebApi.Tests.Controllers;

/// <summary>
///     UC-40 against PostgreSQL: apps create, find and read their seller's customers; members search and view them, and
///     an Owner or Admin exports one's data. Every endpoint answers another seller's customer as if it did not exist.
/// </summary>
public class CustomersTests(FunctionalFixture fixture) : SubscriptionShopTest(fixture)
{
    private static Task<Customer> CustomerAsync(WebApiHost<Program> server, Shop shop) =>
        QueryDatabaseAsync(server, context => context.Customers.AsNoTracking()
            .SingleAsync(x => x.Id == shop.Subscription.CustomerId, Token));

    private static JsonElement Data(JsonElement body) => body.GetProperty("data");

    [FunctionalFact]
    public async Task GivenAnApp_WhenItCreatesFindsAndReadsACustomer_ThenEachAnswersTheKeysSellersCustomer()
    {
        // Given
        var server = Server();
        var shop = await SubscribeAsync(server);
        var other = await SubscribeAsync(server);
        var subscribed = await CustomerAsync(server, shop);
        var stranger = await CustomerAsync(server, other);
        var email = $"grace.{Guid.NewGuid():N}@example.com";
        var body = new { email, name = "Grace Hopper", billingCountry = "US", reference = "user-7" };

        // When (App API steps 1 to 3)
        var created = await SendAsync(server, HttpMethod.Post, "/api/v1/customers", shop.Key, body, "create-1");
        var repeated = await SendAsync(server, HttpMethod.Post, "/api/v1/customers", shop.Key, body, "create-1");
        var taken = await SendAsync(server, HttpMethod.Post, "/api/v1/customers", shop.Key,
            body with { email = email.ToUpperInvariant() }, "create-2");
        var found = await SendAsync(server, HttpMethod.Get, $"/api/v1/customers?email={email}", shop.Key);
        var read = await SendAsync(server, HttpMethod.Get, $"/api/v1/customers/{subscribed.PublicId}", shop.Key);
        var foreign = await SendAsync(server, HttpMethod.Get, $"/api/v1/customers/{stranger.PublicId}", shop.Key);

        // Then
        Assert.Equal((HttpStatusCode.Created, HttpStatusCode.Created, HttpStatusCode.Conflict, HttpStatusCode.OK,
                HttpStatusCode.OK, HttpStatusCode.NotFound),
            (created.StatusCode, repeated.StatusCode, taken.StatusCode, found.StatusCode, read.StatusCode,
                foreign.StatusCode));
        var customer = Data(await BodyAsync(created));
        var id = customer.GetProperty("id").GetGuid();
        Assert.Equal((email, "user-7", JsonValueKind.Null), (customer.GetProperty("email").GetString(),
            customer.GetProperty("reference").GetString(), customer.GetProperty("deletedAt").ValueKind));
        Assert.Equal(id, Data(await BodyAsync(repeated)).GetProperty("id").GetGuid());
        Assert.Equal(id, Assert.Single(Data(await BodyAsync(found)).EnumerateArray()).GetProperty("id").GetGuid());
        var records = Data(await BodyAsync(read));
        Assert.Equal(shop.Subscription.PublicId,
            Assert.Single(records.GetProperty("subscriptions").EnumerateArray()).GetProperty("id").GetGuid());
        Assert.Single(records.GetProperty("bills").EnumerateArray());
        Assert.Equal("Succeeded",
            Assert.Single(records.GetProperty("payments").EnumerateArray()).GetProperty("state").GetString());
    }

    [FunctionalFact]
    public async Task GivenAnAdmin_WhenTheySearchOpenAndExportACustomer_ThenOnlyTheirSellersCustomerIsShown()
    {
        // Given
        var server = Server();
        var shop = await SubscribeAsync(server);
        var other = await SubscribeAsync(server);
        var customer = await CustomerAsync(server, shop);
        var stranger = await CustomerAsync(server, other);
        var token = await MemberAsync(server, shop.Seller, MemberRole.Admin);
        var path = $"/api/sellers/{shop.Seller.PublicId}/customers";

        // When (seller area, steps 1 to 4)
        var searched = await SendAsync(server, HttpMethod.Get, $"{path}?search=LOVELACE", token);
        var opened = await SendAsync(server, HttpMethod.Get, $"{path}/{customer.PublicId}", token);
        var exported = await SendAsync(server, HttpMethod.Get, $"{path}/{customer.PublicId}/export", token);
        var foreign = await SendAsync(server, HttpMethod.Get, $"{path}/{stranger.PublicId}", token);
        var foreignExport = await SendAsync(server, HttpMethod.Get, $"{path}/{stranger.PublicId}/export", token);

        // Then
        Assert.Equal((HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.NotFound,
                HttpStatusCode.NotFound),
            (searched.StatusCode, opened.StatusCode, exported.StatusCode, foreign.StatusCode,
                foreignExport.StatusCode));
        Assert.Equal(customer.PublicId,
            Assert.Single(Data(await BodyAsync(searched)).EnumerateArray()).GetProperty("id").GetGuid());
        var page = Data(await BodyAsync(opened));
        var bill = Assert.Single(page.GetProperty("bills").EnumerateArray());
        Assert.Equal("Succeeded",
            Assert.Single(bill.GetProperty("payments").EnumerateArray()).GetProperty("state").GetString());
        Assert.Equal("application/json", exported.Content.Headers.ContentType!.MediaType);
        Assert.Equal($"customer-{customer.PublicId}.json",
            exported.Content.Headers.ContentDisposition!.FileName!.Trim('"'));
        var export = await BodyAsync(exported);
        Assert.Equal((customer.Email, shop.Seller.Name), (export.GetProperty("customer").GetProperty("email")
            .GetString(), export.GetProperty("seller").GetString()));
        Assert.Single(export.GetProperty("payments").EnumerateArray());
        Assert.Single(export.GetProperty("paymentMethods").EnumerateArray());
    }

    [FunctionalFact]
    public async Task GivenAViewer_WhenTheyExportACustomer_ThenItIsForbiddenButTheyCanSearch()
    {
        // AF-04
        var server = Server();
        var shop = await SubscribeAsync(server);
        var customer = await CustomerAsync(server, shop);
        var token = await MemberAsync(server, shop.Seller, MemberRole.Viewer);
        var path = $"/api/sellers/{shop.Seller.PublicId}/customers";

        var searched = await SendAsync(server, HttpMethod.Get, path, token);
        var exported = await SendAsync(server, HttpMethod.Get, $"{path}/{customer.PublicId}/export", token);

        Assert.Equal((HttpStatusCode.OK, HttpStatusCode.Forbidden), (searched.StatusCode, exported.StatusCode));
        Assert.False((await BodyAsync(exported)).GetProperty("success").GetBoolean());
    }

    [FunctionalFact]
    public async Task GivenNoKey_WhenAnAppCreatesACustomer_ThenItIsRefused()
    {
        // AF-05
        var server = Server();

        var response = await SendAsync(server, HttpMethod.Post, "/api/v1/customers", null,
            new { email = "a@example.com", name = "A", billingCountry = "BR" }, "k");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [FunctionalFact]
    public async Task GivenAnOwner_WhenTheyEraseASubscribedCustomer_ThenTheirDataIsGoneAndTheirRecordsKept()
    {
        // UC-41 against PostgreSQL
        var server = Server();
        var shop = await SubscribeAsync(server);
        var customer = await CustomerAsync(server, shop);
        var token = await MemberAsync(server, shop.Seller, MemberRole.Owner);
        var path = $"/api/sellers/{shop.Seller.PublicId}/customers/{customer.PublicId}/erase";

        var erased = await SendAsync(server, HttpMethod.Post, path, token);
        var again = await SendAsync(server, HttpMethod.Post, path, token);
        var recreated = await SendAsync(server, HttpMethod.Post, "/api/v1/customers", shop.Key,
            new { email = customer.Email, name = "Ada", billingCountry = "BR" }, "recreate-1");

        Assert.Equal((HttpStatusCode.OK, HttpStatusCode.Conflict, HttpStatusCode.Created),
            (erased.StatusCode, again.StatusCode, recreated.StatusCode));
        var stored = await CustomerAsync(server, shop);
        Assert.Equal(((string?)null, (string?)null, (string?)null), (stored.Email, stored.Name, stored.Reference));
        Assert.NotNull(stored.DeletedAt);
        var (subscription, methods, bills, events) = await QueryDatabaseAsync(server, async context => (
            await context.Subscriptions.AsNoTracking().SingleAsync(x => x.CustomerId == stored.Id, Token),
            await context.PaymentMethods.AsNoTracking().Where(x => x.CustomerId == stored.Id).ToListAsync(Token),
            await context.Bills.AsNoTracking().CountAsync(x => x.CustomerId == stored.Id, Token),
            await context.Events.AsNoTracking().Where(x => x.SellerId == shop.Seller.Id).Select(x => x.Type)
                .ToListAsync(Token)));
        Assert.Equal(SubscriptionState.Canceled, subscription.State);
        Assert.All(methods, x => Assert.Equal(SavedMethodState.Removed, x.State));
        Assert.Equal(1, bills);
        Assert.Contains(EventTypes.CustomerDeleted, events);
    }

    [FunctionalFact]
    public async Task GivenAViewer_WhenTheyEraseACustomer_ThenItIsForbidden()
    {
        // UC-41 AF-01
        var server = Server();
        var shop = await SubscribeAsync(server);
        var customer = await CustomerAsync(server, shop);
        var token = await MemberAsync(server, shop.Seller, MemberRole.Viewer);

        var response = await SendAsync(server, HttpMethod.Post,
            $"/api/sellers/{shop.Seller.PublicId}/customers/{customer.PublicId}/erase", token);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.NotNull((await CustomerAsync(server, shop)).Email);
    }
}
