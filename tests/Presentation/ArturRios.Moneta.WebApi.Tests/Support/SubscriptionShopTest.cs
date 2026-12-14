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

namespace ArturRios.Moneta.WebApi.Tests.Support;

/// <summary>A seller's subscription bought at a real checkout, and the ways its customer, app and members call it.</summary>
public abstract class SubscriptionShopTest(FunctionalFixture fixture) : FunctionalTest(fixture)
{
    private readonly Guid _person = Guid.NewGuid();
    private readonly FakePaymentGatewayFactory _fake = new("fake");
    private readonly string _account = $"acct_{Guid.NewGuid():N}";

    protected sealed record Shop(Subscription Subscription, Seller Seller, string Key, Price Higher, Price Cheaper);

    /// <summary>The fake company behind every shop's card account.</summary>
    protected FakePaymentGateway Company => (FakePaymentGateway)_fake.Create(new Dictionary<string, string>
    {
        [FakePaymentGatewayFactory.AccountField] = _account
    }).Value!;

    /// <summary>Posts the company's <paramref name="notification" /> to the shop's card account webhook.</summary>
    protected async Task<HttpResponseMessage> NotifyAsync(WebApiHost<Program> server, Shop shop,
        GatewayNotification notification)
    {
        var account = await QueryDatabaseAsync(server, context => context.PaymentAccounts.AsNoTracking()
            .SingleAsync(x => x.SellerId == shop.Seller.Id, Token));
        var request = new HttpRequestMessage(HttpMethod.Post, $"/webhooks/fake/{account.PublicId}")
        {
            Content = new StringContent(notification.Body, System.Text.Encoding.UTF8, "application/json")
        };

        foreach (var (name, value) in notification.Headers)
        {
            request.Headers.TryAddWithoutValidation(name, value);
        }

        return await server.Client.SendAsync(request, Token);
    }

    protected WebApiHost<Program> Server() => StartServer(options => options.ConfigureServices = services =>
    {
        services.RemoveAll<IPaymentGatewayFactory>();
        services.AddSingleton<IPaymentGatewayFactory>(_fake);
    });

    /// <summary>
    ///     A seller with a card account, an app key, a coupon <c>SAVE10</c>, and its monthly plan at 10.00 paid at a
    ///     checkout with a saved card; it also sells the plan at 20.00 and at 5.00.
    /// </summary>
    protected async Task<Shop> SubscribeAsync(WebApiHost<Program> server)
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

    protected static async Task<string> SignInAsync(WebApiHost<Program> server, long customerId)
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

    protected async Task<string> MemberAsync(WebApiHost<Program> server, Seller seller, MemberRole role)
    {
        await using var scope = server.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        context.Members.Add(Member.Create(await context.Sellers.SingleAsync(x => x.Id == seller.Id, Token), _person,
            "Ada", $"ada-{Guid.NewGuid():N}@example.com", role, DateTimeOffset.UtcNow));
        await context.SaveChangesAsync(Token);

        return Fixture.IssueToken(_person);
    }

    protected static Task<HttpResponseMessage> SendAsync(WebApiHost<Program> server, HttpMethod method, string path,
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

    protected static async Task<JsonElement> BodyAsync(HttpResponseMessage response) =>
        await response.Content.ReadFromJsonAsync<JsonElement>(Token);

    protected static Task<Subscription> ReadAsync(WebApiHost<Program> server, Subscription subscription) =>
        QueryDatabaseAsync(server, context => context.Subscriptions.AsNoTracking().Include(x => x.Price)
            .Include(x => x.ScheduledPrice).Include(x => x.Coupon).SingleAsync(x => x.Id == subscription.Id, Token));

    protected static Task<List<Bill>> ChangeBillsAsync(WebApiHost<Program> server, Subscription subscription) =>
        QueryDatabaseAsync(server, context => context.Bills.AsNoTracking()
            .Where(x => x.SubscriptionId == subscription.Id && x.Reason == BillReason.Change).ToListAsync(Token));
}
