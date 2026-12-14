using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using ArturRios.Billing.Gateway;
using ArturRios.Billing.Testing;
using ArturRios.Moneta.Data.Configuration;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Shared.Secrets;
using ArturRios.Moneta.WebApi.Tests.Support;
using ArturRios.Util.Test.Attributes;
using ArturRios.Util.Test.Functional;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace ArturRios.Moneta.WebApi.Tests.Controllers;

/// <summary>
///     UC-28 against PostgreSQL: the customer, the seller's app and a member change a subscription bought at a real
///     checkout.
/// </summary>
public class SubscriptionChangesTests(FunctionalFixture fixture) : FunctionalTest(fixture)
{
    private readonly Guid _person = Guid.NewGuid();
    private readonly FakePaymentGatewayFactory _fake = new("fake");
    private readonly string _account = $"acct_{Guid.NewGuid():N}";

    private sealed record Shop(Subscription Subscription, Seller Seller, string Key, Price Higher, Price Cheaper);

    private WebApiHost<Program> Server() => StartServer(options => options.ConfigureServices = services =>
    {
        services.RemoveAll<IPaymentGatewayFactory>();
        services.AddSingleton<IPaymentGatewayFactory>(_fake);
    });

    /// <summary>
    ///     A seller with a card account, an app key, a coupon <c>SAVE10</c>, and its monthly plan at 10.00 paid at a
    ///     checkout with a saved card; it also sells the plan at 20.00 and at 5.00.
    /// </summary>
    private async Task<Shop> SubscribeAsync(WebApiHost<Program> server)
    {
        var now = DateTimeOffset.UtcNow;
        var email = $"ada.{Guid.NewGuid():N}@example.com";
        var seller = Seller.Create($"Shop {Guid.NewGuid():N}"[..24], "BR", now);
        var integration = Integration.Create(seller, "App", _person, now);
        var (_, key) = integration.IssueKey(_person, now);
        var product = Product.Create(seller, "Pro", "The pro plan", ProductKind.Plan, _person, now);
        var price = Price.Create(product, new PriceTerms(1000, 300, PriceInterval.Monthly, null, false), _person, now);
        var higher = Price.Create(product, new PriceTerms(2000, null, PriceInterval.Monthly, null, false), _person, now);
        var cheaper = Price.Create(product, new PriceTerms(500, null, PriceInterval.Monthly, null, false), _person, now);
        var coupon = Coupon.Create(seller, new CouponTerms("SAVE10", 10m, null, null, CouponDuration.Forever, null,
            null, null), [], _person, now);
        var checkout = Checkout.Open(integration, new CheckoutTerms(price, 1, null, null, email, null,
            new Dictionary<string, string>(), "https://app.example.com/ok", "https://app.example.com/back",
            now.AddHours(2)), now);

        await using (var scope = server.Services.CreateAsyncScope())
        {
            var protector = scope.ServiceProvider.GetRequiredService<ISecretProtector>();
            var account = PaymentAccount.Connect(seller, "fake", protector.Protect(JsonSerializer.Serialize(
                    new Dictionary<string, string> { [FakePaymentGatewayFactory.AccountField] = _account })),
                protector.CurrentVersion, new Dictionary<string, string>(), [PaymentMethodKind.Card], ["BRL"],
                _person, now);
            var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            context.Sellers.Add(seller);
            context.Integrations.Add(integration);
            context.Products.Add(product);
            context.Prices.AddRange(price, higher, cheaper);
            context.Coupons.Add(coupon);
            context.PaymentAccounts.Add(account);
            context.Checkouts.Add(checkout);
            await context.SaveChangesAsync(Token);
            context.PaymentOrderEntries.Add(new PaymentOrderEntry
            {
                SellerId = seller.Id,
                Method = PaymentMethodKind.Card,
                Currency = "BRL",
                PaymentAccount = account,
                Position = 1
            });
            await context.SaveChangesAsync(Token);
        }

        await server.Client.PutAsJsonAsync($"/api/checkouts/{checkout.PublicId}/customer",
            new { email, name = "Ada Lovelace", billingCountry = "BR" }, Token);
        await server.Client.PostAsync($"/api/checkouts/{checkout.PublicId}/card-entry", null, Token);
        await server.Client.PostAsJsonAsync($"/api/checkouts/{checkout.PublicId}/payments",
            new { entryToken = "tok_visa" }, Token);

        var subscription = await QueryDatabaseAsync(server, context => context.Subscriptions.AsNoTracking()
            .SingleAsync(x => x.SellerId == seller.Id, Token));

        return new Shop(subscription, seller, key, higher, cheaper);
    }

    private static async Task<string> SignInAsync(WebApiHost<Program> server, long customerId)
    {
        string token;

        await using (var scope = server.Services.CreateAsyncScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var customer = await context.Customers.SingleAsync(x => x.Id == customerId, Token);
            (var link, token) = SessionLink.Create(customer, null, TimeSpan.FromMinutes(15), DateTimeOffset.UtcNow);
            context.SessionLinks.Add(link);
            await context.SaveChangesAsync(Token);
        }

        var opened = await server.Client.PostAsJsonAsync("/api/customer-area/sessions", new { token }, Token);

        return (await opened.Content.ReadFromJsonAsync<JsonElement>(Token)).GetProperty("data").GetProperty("token")
            .GetString()!;
    }

    private async Task<string> MemberAsync(WebApiHost<Program> server, Seller seller, MemberRole role)
    {
        await using var scope = server.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        context.Members.Add(Member.Create(await context.Sellers.SingleAsync(x => x.Id == seller.Id, Token), _person,
            "Ada", $"ada-{Guid.NewGuid():N}@example.com", role, DateTimeOffset.UtcNow));
        await context.SaveChangesAsync(Token);

        return Fixture.IssueToken(_person);
    }

    private static Task<HttpResponseMessage> SendAsync(WebApiHost<Program> server, HttpMethod method, string path,
        string? bearer, object? body = null, string? idempotencyKey = null)
    {
        var request = new HttpRequestMessage(method, path);

        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        if (bearer is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
        }

        if (idempotencyKey is not null)
        {
            request.Headers.Add("Idempotency-Key", idempotencyKey);
        }

        return server.Client.SendAsync(request, Token);
    }

    private static async Task<JsonElement> BodyAsync(HttpResponseMessage response) =>
        await response.Content.ReadFromJsonAsync<JsonElement>(Token);

    private static Task<Subscription> ReadAsync(WebApiHost<Program> server, Subscription subscription) =>
        QueryDatabaseAsync(server, context => context.Subscriptions.AsNoTracking().Include(x => x.Price)
            .Include(x => x.ScheduledPrice).Include(x => x.Coupon).SingleAsync(x => x.Id == subscription.Id, Token));

    private static Task<List<Bill>> ChangeBillsAsync(WebApiHost<Program> server, Subscription subscription) =>
        QueryDatabaseAsync(server, context => context.Bills.AsNoTracking()
            .Where(x => x.SubscriptionId == subscription.Id && x.Reason == BillReason.Change).ToListAsync(Token));

    [FunctionalFact]
    public async Task GivenACustomerSession_WhenItUpgrades_ThenTheDifferenceIsChargedOnItsCardAndTheChangeApplies()
    {
        // Given
        var server = Server();
        var shop = await SubscribeAsync(server);
        var session = await SignInAsync(server, shop.Subscription.CustomerId);

        // When (step 1)
        var prices = await SendAsync(server, HttpMethod.Get,
            $"/api/customer-area/subscriptions/{shop.Subscription.PublicId}/prices", session);
        var changed = await SendAsync(server, HttpMethod.Post,
            $"/api/customer-area/subscriptions/{shop.Subscription.PublicId}/change", session,
            new { priceId = shop.Higher.PublicId });

        // Then (steps 3 and 6)
        Assert.Equal(HttpStatusCode.OK, prices.StatusCode);
        Assert.Equal(3, (await BodyAsync(prices)).GetProperty("data").GetArrayLength());
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        var data = (await BodyAsync(changed)).GetProperty("data");
        Assert.Equal(shop.Higher.PublicId, data.GetProperty("subscription").GetProperty("priceId").GetGuid());
        Assert.Equal("Paid", data.GetProperty("bill").GetProperty("state").GetString());
        Assert.Equal(1000, data.GetProperty("bill").GetProperty("total").GetInt64());
        Assert.Equal(shop.Higher.Id, (await ReadAsync(server, shop.Subscription)).PriceId);
        var bill = Assert.Single(await ChangeBillsAsync(server, shop.Subscription));
        Assert.Equal((shop.Higher.Id, 1, false), (bill.ChangePriceId, bill.ChangeQuantity, bill.ChangeStartsPeriod));
    }

    [FunctionalFact]
    public async Task GivenAnotherCustomersSubscription_WhenACustomerSessionChangesIt_ThenItIsAsIfItDidNotExist()
    {
        var server = Server();
        var mine = await SubscribeAsync(server);
        var theirs = await SubscribeAsync(server);
        var session = await SignInAsync(server, mine.Subscription.CustomerId);

        var changed = await SendAsync(server, HttpMethod.Post,
            $"/api/customer-area/subscriptions/{theirs.Subscription.PublicId}/change", session,
            new { priceId = theirs.Higher.PublicId });
        var prices = await SendAsync(server, HttpMethod.Get,
            $"/api/customer-area/subscriptions/{theirs.Subscription.PublicId}/prices", session);

        Assert.Equal(HttpStatusCode.NotFound, changed.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, prices.StatusCode);
        Assert.Empty(await ChangeBillsAsync(server, theirs.Subscription));
    }

    [FunctionalFact]
    public async Task GivenTheApp_WhenItRepeatsAnUpgradeWithItsIdempotencyKey_ThenItIsChargedOnceAndAnsweredAlike()
    {
        var server = Server();
        var shop = await SubscribeAsync(server);
        var path = $"/api/v1/subscriptions/{shop.Subscription.PublicId}/change";

        var first = await SendAsync(server, HttpMethod.Post, path, shop.Key, new { priceId = shop.Higher.PublicId },
            "change-1");
        var again = await SendAsync(server, HttpMethod.Post, path, shop.Key, new { priceId = shop.Higher.PublicId },
            "change-1");

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(await first.Content.ReadAsStringAsync(Token)),
            JsonNode.Parse(await again.Content.ReadAsStringAsync(Token))));
        Assert.Equal(shop.Higher.PublicId, (await BodyAsync(first)).GetProperty("data").GetProperty("priceId").GetGuid());
        Assert.Single(await ChangeBillsAsync(server, shop.Subscription));
    }

    [FunctionalFact]
    public async Task GivenTheApp_WhenItMovesToACheaperPrice_ThenTheChangeIsScheduledForTheRenewal()
    {
        var server = Server();
        var shop = await SubscribeAsync(server);

        var changed = await SendAsync(server, HttpMethod.Post,
            $"/api/v1/subscriptions/{shop.Subscription.PublicId}/change", shop.Key, new { priceId = shop.Cheaper.PublicId });

        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        var data = (await BodyAsync(changed)).GetProperty("data");
        Assert.Equal(shop.Cheaper.PublicId, data.GetProperty("scheduledPriceId").GetGuid());
        Assert.NotEqual(shop.Cheaper.PublicId, data.GetProperty("priceId").GetGuid());
        Assert.Equal(shop.Cheaper.Id, (await ReadAsync(server, shop.Subscription)).ScheduledPriceId);
        Assert.Empty(await ChangeBillsAsync(server, shop.Subscription));
    }

    [FunctionalFact]
    public async Task GivenTheApp_WhenItSetsAndRemovesACoupon_ThenTheSubscriptionHasItThenNone()
    {
        var server = Server();
        var shop = await SubscribeAsync(server);
        var path = $"/api/v1/subscriptions/{shop.Subscription.PublicId}/coupon";

        var unknown = await SendAsync(server, HttpMethod.Put, path, shop.Key, new { couponCode = "NOPE" });
        var set = await SendAsync(server, HttpMethod.Put, path, shop.Key, new { couponCode = "save10" });
        var coupon = (await ReadAsync(server, shop.Subscription)).Coupon;
        var removed = await SendAsync(server, HttpMethod.Delete, path, shop.Key);

        Assert.Equal(HttpStatusCode.BadRequest, unknown.StatusCode);
        Assert.Equal(HttpStatusCode.OK, set.StatusCode);
        Assert.Equal("SAVE10", (await BodyAsync(set)).GetProperty("data").GetProperty("couponCode").GetString());
        Assert.Equal(("SAVE10", 1), (coupon!.Code, coupon.Uses));
        Assert.Equal(HttpStatusCode.OK, removed.StatusCode);
        Assert.Null((await ReadAsync(server, shop.Subscription)).CouponId);
    }

    [FunctionalFact]
    public async Task GivenNoKeyOrAnotherSellersKey_WhenAChangeIsAsked_ThenItIsRefused()
    {
        var server = Server();
        var shop = await SubscribeAsync(server);
        var other = await SubscribeAsync(server);
        var path = $"/api/v1/subscriptions/{shop.Subscription.PublicId}/change";

        var anonymous = await SendAsync(server, HttpMethod.Post, path, null, new { quantity = 1 });
        var stranger = await SendAsync(server, HttpMethod.Post, path, other.Key, new { quantity = 1 });

        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, stranger.StatusCode);
    }

    [FunctionalFact]
    public async Task GivenAnAdmin_WhenTheyUpgradeAndSetACoupon_ThenBothApply()
    {
        var server = Server();
        var shop = await SubscribeAsync(server);
        var token = await MemberAsync(server, shop.Seller, MemberRole.Admin);

        var changed = await SendAsync(server, HttpMethod.Post,
            $"/api/sellers/{shop.Seller.PublicId}/subscriptions/{shop.Subscription.PublicId}/change", token,
            new { priceId = shop.Higher.PublicId, couponCode = "SAVE10" });

        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        var stored = await ReadAsync(server, shop.Subscription);
        Assert.Equal((shop.Higher.Id, "SAVE10"), (stored.PriceId, stored.Coupon!.Code));
        Assert.Single(await ChangeBillsAsync(server, shop.Subscription));
    }

    [FunctionalFact]
    public async Task GivenAViewer_WhenTheyTryAChange_ThenTheyAreRefusedWith403()
    {
        var server = Server();
        var shop = await SubscribeAsync(server);
        var token = await MemberAsync(server, shop.Seller, MemberRole.Viewer);

        var changed = await SendAsync(server, HttpMethod.Post,
            $"/api/sellers/{shop.Seller.PublicId}/subscriptions/{shop.Subscription.PublicId}/change", token,
            new { priceId = shop.Higher.PublicId });

        Assert.Equal(HttpStatusCode.Forbidden, changed.StatusCode);
        Assert.Equal(shop.Subscription.PriceId, (await ReadAsync(server, shop.Subscription)).PriceId);
    }
}
