using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ArturRios.Billing.Gateway;
using ArturRios.Billing.Testing;
using ArturRios.Moneta.Data.Configuration;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Shared.Payments;
using ArturRios.Moneta.Shared.Secrets;
using ArturRios.Moneta.WebApi.Tests.Support;
using ArturRios.Util.Test.Attributes;
using ArturRios.Util.Test.Functional;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace ArturRios.Moneta.WebApi.Tests.Controllers;

public class CheckoutPageControllerTests(FunctionalFixture fixture) : FunctionalTest(fixture)
{
    private const string Card = "tok_visa";

    private readonly Guid _person = Guid.NewGuid();
    private readonly FakePaymentGatewayFactory _fake = new("fake");
    private readonly string _account = $"acct_{Guid.NewGuid():N}";

    private WebApiHost<Program> Server() => StartServer(options => options.ConfigureServices = services =>
    {
        services.RemoveAll<IPaymentGatewayFactory>();
        services.AddSingleton<IPaymentGatewayFactory>(_fake);
    });

    private FakePaymentGateway Gateway => (FakePaymentGateway)_fake.Create(new Dictionary<string, string>
    {
        [FakePaymentGatewayFactory.AccountField] = _account
    }).Value!;

    /// <summary>A seller with a card account for BRL and USD, and a checkout for its plan or one-off product.</summary>
    private async Task<Checkout> CheckoutAsync(WebApiHost<Program> server, ProductKind kind = ProductKind.Plan,
        SellerState state = SellerState.Active)
    {
        var now = DateTimeOffset.UtcNow;
        var seller = Seller.Create($"Shop {Guid.NewGuid():N}"[..24], "BR", now);
        seller.State = state;
        var integration = Integration.Create(seller, "App", _person, now);
        var product = Product.Create(seller, "Pro", "The pro plan", kind, _person, now);
        var price = Price.Create(product, new PriceTerms(1000, 300, kind == ProductKind.Plan ? PriceInterval.Monthly : null,
            null, false), _person, now);

        await using var scope = server.Services.CreateAsyncScope();
        var protector = scope.ServiceProvider.GetRequiredService<ISecretProtector>();
        var account = PaymentAccount.Connect(seller, "fake",
            protector.Protect(JsonSerializer.Serialize(new Dictionary<string, string>
            {
                [FakePaymentGatewayFactory.AccountField] = _account
            })), protector.CurrentVersion, new Dictionary<string, string>(), [PaymentMethodKind.Card],
            ["BRL", "USD"], _person, now);
        var checkout = Checkout.Open(integration, new CheckoutTerms(price, 1, null, null, "ada@example.com", "user-42",
            new Dictionary<string, string> { ["plan"] = "pro" }, "https://app.example.com/ok",
            "https://app.example.com/back", now.AddHours(2)), now);

        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        context.Sellers.Add(seller);
        context.Integrations.Add(integration);
        context.Products.Add(product);
        context.Prices.Add(price);
        context.PaymentAccounts.Add(account);
        context.Checkouts.Add(checkout);
        await context.SaveChangesAsync(Token);
        context.PaymentOrderEntries.AddRange(new[] { "BRL", "USD" }.Select(currency => new PaymentOrderEntry
        {
            SellerId = seller.Id,
            Method = PaymentMethodKind.Card,
            Currency = currency,
            PaymentAccount = account,
            Position = 1
        }));
        await context.SaveChangesAsync(Token);

        return checkout;
    }

    private static Task<HttpResponseMessage> SendAsync(WebApiHost<Program> server, HttpMethod method, string path,
        object? body = null)
    {
        var request = new HttpRequestMessage(method, path);

        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        return server.Client.SendAsync(request, Token);
    }

    private static async Task<JsonElement> JsonAsync(HttpResponseMessage response) =>
        await response.Content.ReadFromJsonAsync<JsonElement>(Token);

    private static async Task<HttpResponseMessage> DetailsAsync(WebApiHost<Program> server, Checkout checkout,
        string country = "BR") => await SendAsync(server, HttpMethod.Put, $"/api/checkouts/{checkout.PublicId}/customer",
        new { email = "Ada@Example.com", name = "Ada Lovelace", billingCountry = country });

    private static Task<HttpResponseMessage> EntryAsync(WebApiHost<Program> server, Checkout checkout) =>
        SendAsync(server, HttpMethod.Post, $"/api/checkouts/{checkout.PublicId}/card-entry");

    private static Task<HttpResponseMessage> PayAsync(WebApiHost<Program> server, Checkout checkout) =>
        SendAsync(server, HttpMethod.Post, $"/api/checkouts/{checkout.PublicId}/payments", new { entryToken = Card });

    [FunctionalFact]
    public async Task GivenACheckout_WhenTheCustomerGivesDetailsAndPaysByCard_ThenThePlanStartsAndTheAppIsTold()
    {
        // Given
        var server = Server();
        var checkout = await CheckoutAsync(server);

        // When
        var page = await SendAsync(server, HttpMethod.Get, $"/api/checkouts/{checkout.PublicId}");
        var details = await DetailsAsync(server, checkout);
        var entry = await EntryAsync(server, checkout);
        var paid = await PayAsync(server, checkout);
        var after = await JsonAsync(await SendAsync(server, HttpMethod.Get, $"/api/checkouts/{checkout.PublicId}"));

        // Then
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        var shown = (await JsonAsync(page)).GetProperty("data").GetProperty("checkout");
        Assert.Equal(("Open", "Pro"), (shown.GetProperty("state").GetString(), shown.GetProperty("productName").GetString()));
        Assert.Equal(1000, (await JsonAsync(details)).GetProperty("data").GetProperty("checkout").GetProperty("total").GetInt64());
        var fields = (await JsonAsync(entry)).GetProperty("data").GetProperty("cardEntry");
        Assert.Equal(("fake", "PayAndSave"), (fields.GetProperty("company").GetString(), fields.GetProperty("mode").GetString()));
        Assert.Equal(HttpStatusCode.OK, paid.StatusCode);
        Assert.Equal("Paid", after.GetProperty("data").GetProperty("checkout").GetProperty("state").GetString());

        await using var scope = server.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var stored = await context.Checkouts.AsNoTracking().Include(x => x.Subscription).ThenInclude(x => x!.DefaultMethod)
            .Include(x => x.Bill).Include(x => x.Customer).SingleAsync(x => x.Id == checkout.Id, Token);
        Assert.Equal((SubscriptionState.Active, "4242", BillState.Paid, "ada@example.com"),
            (stored.Subscription!.State, stored.Subscription.DefaultMethod!.CardLast4, stored.Bill!.State,
                stored.Customer!.NormalizedEmail));
        var payment = await context.Payments.AsNoTracking().SingleAsync(x => x.BillId == stored.BillId, Token);
        Assert.Equal((PaymentState.Succeeded, 1000L), (payment.State, payment.Amount));
        var events = await context.Events.AsNoTracking().Where(x => x.SellerId == stored.SellerId)
            .OrderBy(x => x.Id).Select(x => x.Type).ToListAsync(Token);
        Assert.Equal([EventTypes.CheckoutPaid, EventTypes.SubscriptionCreated], events);
    }

    [FunctionalFact]
    public async Task GivenADeclinedCard_WhenTheCustomerTriesAnother_ThenTheFirstBillIsVoidAndTheSecondPaid()
    {
        // Given
        var server = Server();
        var checkout = await CheckoutAsync(server, ProductKind.OneOff);
        await DetailsAsync(server, checkout);
        Gateway.Script(GatewayOperations.ConfirmCard, GatewayResult<CardConfirmation>.Declined("card_declined"));

        // When
        await EntryAsync(server, checkout);
        var declined = await PayAsync(server, checkout);
        var stale = await PayAsync(server, checkout);
        await EntryAsync(server, checkout);
        var paid = await PayAsync(server, checkout);

        // Then
        Assert.Equal(HttpStatusCode.PaymentRequired, declined.StatusCode);
        Assert.Equal("card_declined", (await JsonAsync(declined)).GetProperty("data").GetProperty("checkout")
            .GetProperty("failureCode").GetString());
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        Assert.Equal(HttpStatusCode.OK, paid.StatusCode);

        await using var scope = server.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var bills = await context.Bills.AsNoTracking().Where(x => x.SellerId == checkout.SellerId).OrderBy(x => x.Id)
            .Select(x => x.State).ToListAsync(Token);
        Assert.Equal([BillState.Void, BillState.Paid], bills);
        var payments = await context.Payments.AsNoTracking().Where(x => x.Bill.SellerId == checkout.SellerId)
            .OrderBy(x => x.Id).Select(x => x.State).ToListAsync(Token);
        Assert.Equal([PaymentState.Failed, PaymentState.Succeeded], payments);
        Assert.Single(await context.Customers.AsNoTracking().Where(x => x.SellerId == checkout.SellerId).ToListAsync(Token));
    }

    [FunctionalFact]
    public async Task GivenTheBanksStep_WhenTheCustomerReturns_ThenThePageReadsThePaymentBack()
    {
        // Given
        var server = Server();
        var checkout = await CheckoutAsync(server);
        await DetailsAsync(server, checkout);
        await EntryAsync(server, checkout);
        Gateway.Script(GatewayOperations.ConfirmCard, GatewayResult<CardConfirmation>.NeedsCustomer("pi_secret"));

        // When
        var waiting = await PayAsync(server, checkout);
        string confirmationId;

        await using (var scope = server.Services.CreateAsyncScope())
        {
            confirmationId = (await scope.ServiceProvider.GetRequiredService<AppDbContext>().Checkouts.AsNoTracking()
                .SingleAsync(x => x.Id == checkout.Id, Token)).ConfirmationId!;
        }

        Gateway.CompleteCustomerStep(confirmationId, succeeded: true);
        var back = await SendAsync(server, HttpMethod.Post, $"/api/checkouts/{checkout.PublicId}/refresh");

        // Then
        Assert.Equal(HttpStatusCode.Accepted, waiting.StatusCode);
        Assert.Equal("pi_secret", (await JsonAsync(waiting)).GetProperty("data").GetProperty("customerAction").GetString());
        Assert.Equal(HttpStatusCode.OK, back.StatusCode);
        Assert.Equal("Paid", (await JsonAsync(back)).GetProperty("data").GetProperty("checkout").GetProperty("state")
            .GetString());
    }

    [FunctionalFact]
    public async Task GivenTwoPaymentsAtOnce_WhenBothArrive_ThenOnlyOneIsTaken()
    {
        // Given
        var server = Server();
        var checkout = await CheckoutAsync(server);
        await DetailsAsync(server, checkout);
        await EntryAsync(server, checkout);

        // When
        var answers = await Task.WhenAll(PayAsync(server, checkout), PayAsync(server, checkout));

        // Then
        Assert.Equal([HttpStatusCode.OK, HttpStatusCode.Conflict],
            answers.Select(answer => answer.StatusCode).Order());
        await using var scope = server.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Single(await context.Payments.AsNoTracking().Where(x => x.Bill.SellerId == checkout.SellerId)
            .ToListAsync(Token));
        Assert.Single(Gateway.Calls, call => call.Operation == GatewayOperations.ConfirmCard);
    }

    [FunctionalFact]
    public async Task GivenASuspendedSeller_WhenTheCustomerAsksForTheCardFields_ThenTheSellerCannotTakePayments()
    {
        // Given
        var server = Server();
        var checkout = await CheckoutAsync(server, state: SellerState.Suspended);
        await DetailsAsync(server, checkout);

        // When
        var entry = await EntryAsync(server, checkout);

        // Then
        Assert.Equal(HttpStatusCode.Forbidden, entry.StatusCode);
    }

    [FunctionalFact]
    public async Task GivenNoCheckout_WhenItsPageIsRead_ThenItIsNotFound()
    {
        // When
        var page = await SendAsync(Server(), HttpMethod.Get, $"/api/checkouts/{Guid.NewGuid()}");

        // Then
        Assert.Equal(HttpStatusCode.NotFound, page.StatusCode);
    }
}
