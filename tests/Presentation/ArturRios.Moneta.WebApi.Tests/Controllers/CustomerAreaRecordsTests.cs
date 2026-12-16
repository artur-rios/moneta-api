using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ArturRios.Billing.Gateway;
using ArturRios.Billing.Testing;
using ArturRios.Moneta.Command.Handlers;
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
///     UC-39 against PostgreSQL: a customer session reads its own subscriptions, bills and details, corrects the
///     details, and signs out.
/// </summary>
public class CustomerAreaRecordsTests(FunctionalFixture fixture) : FunctionalTest(fixture)
{
    private readonly Guid _person = Guid.NewGuid();
    private readonly FakePaymentGatewayFactory _fake = new("fake");
    private readonly string _account = $"acct_{Guid.NewGuid():N}";
    private readonly string _email = $"ada.{Guid.NewGuid():N}@example.com";

    private WebApiHost<Program> Server() => StartServer(options => options.ConfigureServices = services =>
    {
        services.RemoveAll<IPaymentGatewayFactory>();
        services.AddSingleton<IPaymentGatewayFactory>(_fake);
    });

    /// <summary>A seller with one card account, and its monthly plan paid at a checkout with a saved card.</summary>
    private async Task<Subscription> SubscribeAsync(WebApiHost<Program> server)
    {
        var now = DateTimeOffset.UtcNow;
        var seller = Seller.Create($"Shop {Guid.NewGuid():N}"[..24], "BR", now);
        var integration = Integration.Create(seller, "App", _person, now);
        var product = Product.Create(seller, "Pro", "The pro plan", ProductKind.Plan, _person, now);
        var price = Price.Create(product, new PriceTerms(1000, 300, PriceInterval.Monthly, null, false), _person, now);
        var checkout = Checkout.Open(integration, new CheckoutTerms(price, 1, null, null, _email, null,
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
            context.Prices.Add(price);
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
            new { email = _email, name = "Ada Lovelace", billingCountry = "BR" }, Token);
        await server.Client.PostAsync($"/api/checkouts/{checkout.PublicId}/card-entry", null, Token);
        await server.Client.PostAsJsonAsync($"/api/checkouts/{checkout.PublicId}/payments",
            new { entryToken = "tok_visa" }, Token);

        return await QueryDatabaseAsync(server, context => context.Subscriptions.AsNoTracking()
            .Include(x => x.Customer).Include(x => x.DefaultMethod)
            .SingleAsync(x => x.SellerId == seller.Id, Token));
    }

    /// <summary>A customer session for <paramref name="customerId" />, opened from a session link as a customer would.</summary>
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
        Assert.Equal(HttpStatusCode.Created, opened.StatusCode);

        return (await opened.Content.ReadFromJsonAsync<JsonElement>(Token)).GetProperty("data").GetProperty("token")
            .GetString()!;
    }

    private static Task<HttpResponseMessage> SendAsync(WebApiHost<Program> server, HttpMethod method, string path,
        string? session, object? body = null)
    {
        var request = new HttpRequestMessage(method, $"/api/customer-area/{path}");

        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        if (session is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", session);
        }

        return server.Client.SendAsync(request, Token);
    }

    private static async Task<JsonElement> DataAsync(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonElement>(Token)).GetProperty("data");

    [FunctionalFact]
    public async Task GivenAPaymentOfToday_WhenTheCustomerAsksForItsRefund_ThenItIsRefundedAndTheSubscriptionCanceled()
    {
        // Given
        var server = Server();
        var subscription = await SubscribeAsync(server);
        var session = await SignInAsync(server, subscription.CustomerId);
        var payment = (await DataAsync(await SendAsync(server, HttpMethod.Get, "bills", session)))[0]
            .GetProperty("payments")[0];

        // When (UC-33 steps 1 to 4)
        var refunded = await SendAsync(server, HttpMethod.Post,
            $"payments/{payment.GetProperty("id").GetString()}/refund", session);
        var again = await SendAsync(server, HttpMethod.Post,
            $"payments/{payment.GetProperty("id").GetString()}/refund", session);

        // Then
        Assert.Equal("Automatic", payment.GetProperty("refundOption").GetString());
        Assert.Equal((HttpStatusCode.Created, HttpStatusCode.Conflict), (refunded.StatusCode, again.StatusCode));
        var refund = (await DataAsync(refunded)).GetProperty("refund");
        Assert.Equal(("Automatic", "Succeeded"), (refund.GetProperty("kind").GetString(),
            refund.GetProperty("state").GetString()));
        var stored = await QueryDatabaseAsync(server, context => context.Subscriptions.AsNoTracking()
            .SingleAsync(x => x.Id == subscription.Id, Token));
        Assert.Equal(SubscriptionState.Canceled, stored.State);
    }

    [FunctionalFact]
    public async Task GivenACustomerSession_WhenItReadsTheArea_ThenItsSubscriptionBillsAndDetailsAreShown()
    {
        // Given
        var server = Server();
        var subscription = await SubscribeAsync(server);
        var session = await SignInAsync(server, subscription.CustomerId);

        // When (steps 1 and 2)
        var subscriptions = await SendAsync(server, HttpMethod.Get, "subscriptions", session);
        var bills = await SendAsync(server, HttpMethod.Get, "bills", session);
        var details = await SendAsync(server, HttpMethod.Get, "details", session);

        // Then
        Assert.Equal(HttpStatusCode.OK, subscriptions.StatusCode);
        var view = Assert.Single((await DataAsync(subscriptions)).EnumerateArray());
        Assert.Equal((subscription.PublicId, "Active", "Pro", "BRL", 1000L, 1000L),
            (view.GetProperty("id").GetGuid(), view.GetProperty("state").GetString(),
                view.GetProperty("productName").GetString(), view.GetProperty("currency").GetString(),
                view.GetProperty("unitAmount").GetInt64(), view.GetProperty("nextChargeAmount").GetInt64()));
        Assert.Equal(subscription.CurrentPeriodEnd, view.GetProperty("nextChargeAt").GetDateTimeOffset());
        Assert.Equal(subscription.DefaultMethod!.CardLast4,
            view.GetProperty("defaultMethod").GetProperty("cardLast4").GetString());
        Assert.False(view.GetProperty("defaultMethod").TryGetProperty("token", out _));

        Assert.Equal(HttpStatusCode.OK, bills.StatusCode);
        var bill = Assert.Single((await DataAsync(bills)).EnumerateArray());
        Assert.Equal(("Paid", 1000L, subscription.PublicId), (bill.GetProperty("state").GetString(),
            bill.GetProperty("total").GetInt64(), bill.GetProperty("subscriptionId").GetGuid()));
        var payment = Assert.Single(bill.GetProperty("payments").EnumerateArray());
        Assert.Equal("Succeeded", payment.GetProperty("state").GetString());

        var stored = await DataAsync(details);
        Assert.Equal(("Ada Lovelace", _email, "BR"), (stored.GetProperty("name").GetString(),
            stored.GetProperty("email").GetString(), stored.GetProperty("billingCountry").GetString()));
    }

    [FunctionalFact]
    public async Task GivenAnotherCustomerOfTheSameSeller_WhenTheyReadTheArea_ThenTheFirstCustomersRecordsAreNotShown()
    {
        // FR-AU-12
        var server = Server();
        var subscription = await SubscribeAsync(server);
        Customer other;
        await using (var scope = server.Services.CreateAsyncScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var seller = await context.Sellers.SingleAsync(x => x.Id == subscription.SellerId, Token);
            other = Customer.Create(seller, $"bob.{Guid.NewGuid():N}@example.com", "Bob", "BR", null,
                DateTimeOffset.UtcNow);
            context.Customers.Add(other);
            await context.SaveChangesAsync(Token);
        }

        var session = await SignInAsync(server, other.Id);

        Assert.Empty((await DataAsync(await SendAsync(server, HttpMethod.Get, "subscriptions", session)))
            .EnumerateArray());
        Assert.Empty((await DataAsync(await SendAsync(server, HttpMethod.Get, "bills", session))).EnumerateArray());
    }

    [FunctionalFact]
    public async Task GivenAPaidBillsReceipt_WhenTheCustomerReadsIt_ThenItIsShownAndOnlyToThem()
    {
        // Given (UC-36 steps 1 and 2)
        var server = Server();
        var subscription = await SubscribeAsync(server);
        Customer other;
        await using (var scope = server.Services.CreateAsyncScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var bill = await context.Bills.Include(x => x.Seller).Include(x => x.Customer).Include(x => x.Lines)
                .SingleAsync(x => x.Subscription!.Id == subscription.Id, Token);
            var receipts = scope.ServiceProvider.GetRequiredService<Receipts>();
            Assert.True(await receipts.IssueAsync(bill, Token));
            Assert.DoesNotContain(bill.Id, (await receipts.DueAsync(10_000, Token)).Select(x => x.Id));
            other = Customer.Create(bill.Seller, $"bob.{Guid.NewGuid():N}@example.com", "Bob", "BR", null,
                DateTimeOffset.UtcNow);
            context.Customers.Add(other);
            await context.SaveChangesAsync(Token);
        }

        var session = await SignInAsync(server, subscription.CustomerId);

        // When
        var bills = await DataAsync(await SendAsync(server, HttpMethod.Get, "bills", session));
        var listed = Assert.Single(bills.EnumerateArray());
        var id = listed.GetProperty("receiptId").GetGuid();
        var response = await SendAsync(server, HttpMethod.Get, $"receipts/{id}", session);
        var refused = await SendAsync(server, HttpMethod.Get, $"receipts/{id}",
            await SignInAsync(server, other.Id));

        // Then
        Assert.Equal(1L, listed.GetProperty("receiptNumber").GetInt64());
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var receipt = await DataAsync(response);
        var content = receipt.GetProperty("content");
        Assert.Equal((1L, "Ada Lovelace", 1000L, "Checkout"), (receipt.GetProperty("number").GetInt64(),
            content.GetProperty("customer").GetProperty("name").GetString(),
            content.GetProperty("bill").GetProperty("total").GetInt64(),
            content.GetProperty("bill").GetProperty("reason").GetString()));
        Assert.Equal(HttpStatusCode.NotFound, refused.StatusCode);
    }

    [FunctionalFact]
    public async Task GivenNewDetails_WhenTheCustomerSavesThem_ThenTheyAreKeptAndTheSubscriptionKeepsItsCurrency()
    {
        // Step 3, AF-04
        var server = Server();
        var subscription = await SubscribeAsync(server);
        var session = await SignInAsync(server, subscription.CustomerId);

        var saved = await SendAsync(server, HttpMethod.Put, "details", session,
            new { name = "Ada King", billingCountry = "US", taxNumber = "12-3456789" });

        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        var customer = await QueryDatabaseAsync(server, context => context.Customers.AsNoTracking()
            .SingleAsync(x => x.Id == subscription.CustomerId, Token));
        Assert.Equal(("Ada King", "US", "12-3456789"), (customer.Name, customer.BillingCountry, customer.TaxNumber));
        Assert.Equal("BRL", await QueryDatabaseAsync(server, context => context.Subscriptions.AsNoTracking()
            .Where(x => x.Id == subscription.Id).Select(x => x.Currency).SingleAsync(Token)));
    }

    [FunctionalFact]
    public async Task GivenAnInvalidTaxNumber_WhenSaved_ThenTheFieldIsNamedWith400()
    {
        // AF-02
        var server = Server();
        var subscription = await SubscribeAsync(server);
        var session = await SignInAsync(server, subscription.CustomerId);

        var refused = await SendAsync(server, HttpMethod.Put, "details", session,
            new { name = "Ada", billingCountry = "BR", taxNumber = "111.111.111-11" });

        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Contains("This CPF or CNPJ is not valid.", await refused.Content.ReadAsStringAsync(Token));
    }

    [FunctionalFact]
    public async Task GivenASignedInCustomer_WhenTheySignOut_ThenTheirTokenIsRefused()
    {
        // Step 5 (FR-CA-08, FR-AU-11)
        var server = Server();
        var subscription = await SubscribeAsync(server);
        var session = await SignInAsync(server, subscription.CustomerId);

        var signedOut = await SendAsync(server, HttpMethod.Delete, "session", session);
        var after = await SendAsync(server, HttpMethod.Get, "subscriptions", session);

        Assert.Equal(HttpStatusCode.OK, signedOut.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, after.StatusCode);
        Assert.NotNull(await QueryDatabaseAsync(server, context => context.CustomerSessions.AsNoTracking()
            .Where(x => x.CustomerId == subscription.CustomerId).Select(x => x.EndedAt).SingleAsync(Token)));
    }

    [FunctionalFact]
    public async Task GivenNoCustomerSession_WhenTheAreaIsRead_ThenItIsRefused()
    {
        var server = Server();

        var anonymous = await SendAsync(server, HttpMethod.Get, "subscriptions", null);
        var forged = await SendAsync(server, HttpMethod.Get, "bills", "not-a-session");

        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, forged.StatusCode);
    }

    [FunctionalFact]
    public async Task GivenAMembersToken_WhenItReadsTheCustomerArea_ThenItIsForbidden()
    {
        // FR-AU-12: the customer area answers customer sessions alone.
        var server = Server();

        var member = await SendAsync(server, HttpMethod.Get, "subscriptions", Fixture.IssueToken(_person));

        Assert.Equal(HttpStatusCode.Forbidden, member.StatusCode);
    }
}
