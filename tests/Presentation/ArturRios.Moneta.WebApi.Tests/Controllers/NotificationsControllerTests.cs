using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using ArturRios.Billing.Gateway;
using ArturRios.Billing.Testing;
using ArturRios.Moneta.Command.Handlers;
using ArturRios.Moneta.Command.Jobs;
using ArturRios.Moneta.Data.Configuration;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Shared.Apps;
using ArturRios.Moneta.Shared.Checkouts;
using ArturRios.Moneta.Shared.Secrets;
using ArturRios.Moneta.WebApi.Tests.Support;
using ArturRios.Util.Test.Attributes;
using ArturRios.Util.Test.Functional;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace ArturRios.Moneta.WebApi.Tests.Controllers;

/// <summary>UC-20's notifications (FR-GW-07 – FR-GW-13), fallback across card accounts (AF-06) and settlement (AF-16).</summary>
public class NotificationsControllerTests(FunctionalFixture fixture) : FunctionalTest(fixture)
{
    private const string Card = "tok_visa";

    private readonly Guid _person = Guid.NewGuid();
    private readonly FakePaymentGatewayFactory _fake = new("fake");
    private readonly FakePaymentGatewayFactory _other = new("other");
    private readonly string _firstAccount = $"acct_{Guid.NewGuid():N}";
    private readonly string _secondAccount = $"acct_{Guid.NewGuid():N}";

    private WebApiHost<Program> Server() => StartServer(options => options.ConfigureServices = services =>
    {
        services.RemoveAll<IPaymentGatewayFactory>();
        services.AddSingleton<IPaymentGatewayFactory>(_fake);
        services.AddSingleton<IPaymentGatewayFactory>(_other);
    });

    private FakePaymentGateway First => Fake(_fake, _firstAccount);

    private FakePaymentGateway Second => Fake(_other, _secondAccount);

    private static FakePaymentGateway Fake(FakePaymentGatewayFactory factory, string account) =>
        (FakePaymentGateway)factory.Create(new Dictionary<string, string>
        {
            [FakePaymentGatewayFactory.AccountField] = account
        }).Value!;

    /// <summary>A seller whose BRL card order is a "fake" account, then an "other" one, and a checkout for its plan.</summary>
    private async Task<(Checkout Checkout, PaymentAccount First, PaymentAccount Second)> CheckoutAsync(
        WebApiHost<Program> server)
    {
        var now = DateTimeOffset.UtcNow;
        var seller = Seller.Create($"Shop {Guid.NewGuid():N}"[..24], "BR", now);
        var integration = Integration.Create(seller, "App", _person, now);
        var product = Product.Create(seller, "Pro", "The pro plan", ProductKind.Plan, _person, now);
        var price = Price.Create(product, new PriceTerms(1000, 300, PriceInterval.Monthly, null, false), _person, now);

        await using var scope = server.Services.CreateAsyncScope();
        var protector = scope.ServiceProvider.GetRequiredService<ISecretProtector>();
        PaymentAccount Account(string company, string account) => PaymentAccount.Connect(seller, company,
            protector.Protect(JsonSerializer.Serialize(new Dictionary<string, string>
            {
                [FakePaymentGatewayFactory.AccountField] = account
            })), protector.CurrentVersion, new Dictionary<string, string>(), [PaymentMethodKind.Card], ["BRL"],
            _person, now);
        var first = Account("fake", _firstAccount);
        var second = Account("other", _secondAccount);
        var checkout = Checkout.Open(integration, new CheckoutTerms(price, 1, null, null, "ada@example.com", "user-42",
            new Dictionary<string, string>(), "https://app.example.com/ok", "https://app.example.com/back",
            now.AddHours(2)), now);

        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        context.Sellers.Add(seller);
        context.Integrations.Add(integration);
        context.Products.Add(product);
        context.Prices.Add(price);
        context.PaymentAccounts.AddRange(first, second);
        context.Checkouts.Add(checkout);
        await context.SaveChangesAsync(Token);
        context.PaymentOrderEntries.AddRange(new[] { (first, 1), (second, 2) }.Select(entry => new PaymentOrderEntry
        {
            SellerId = seller.Id,
            Method = PaymentMethodKind.Card,
            Currency = "BRL",
            PaymentAccount = entry.Item1,
            Position = entry.Item2
        }));
        await context.SaveChangesAsync(Token);

        return (checkout, first, second);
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

    private static async Task<HttpResponseMessage> EnterAndPayAsync(WebApiHost<Program> server, Checkout checkout)
    {
        await SendAsync(server, HttpMethod.Put, $"/api/checkouts/{checkout.PublicId}/customer",
            new { email = "ada@example.com", name = "Ada Lovelace", billingCountry = "BR" });
        await SendAsync(server, HttpMethod.Post, $"/api/checkouts/{checkout.PublicId}/card-entry");

        return await SendAsync(server, HttpMethod.Post, $"/api/checkouts/{checkout.PublicId}/payments",
            new { entryToken = Card });
    }

    private static Task<HttpResponseMessage> NotifyAsync(WebApiHost<Program> server, string company,
        PaymentAccount account, GatewayNotification notification)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, $"/webhooks/{company}/{account.PublicId}")
        {
            Content = new StringContent(notification.Body, Encoding.UTF8, "application/json")
        };

        foreach (var (name, value) in notification.Headers)
        {
            request.Headers.TryAddWithoutValidation(name, value);
        }

        return server.Client.SendAsync(request, Token);
    }

    private static async Task<Checkout> StoredAsync(WebApiHost<Program> server, Checkout checkout)
    {
        await using var scope = server.Services.CreateAsyncScope();

        return await scope.ServiceProvider.GetRequiredService<AppDbContext>().Checkouts.AsNoTracking()
            .Include(x => x.PaymentAccount).Include(x => x.Subscription)
            .SingleAsync(x => x.Id == checkout.Id, Token);
    }

    [FunctionalFact]
    public async Task GivenTheBanksStep_WhenTheCompanysNotificationArrivesTwice_ThenTheCheckoutIsPaidOnce()
    {
        // Given
        var server = Server();
        var (checkout, first, _) = await CheckoutAsync(server);
        First.Script(GatewayOperations.ConfirmCard, GatewayResult<CardConfirmation>.NeedsCustomer("pi_secret"));
        await EnterAndPayAsync(server, checkout);
        var waiting = await StoredAsync(server, checkout);
        First.CompleteCustomerStep(waiting.ConfirmationId!, true);
        var notification = First.Notify(GatewayEventTypes.MethodSaved, waiting.ConfirmationId!, null,
            DateTimeOffset.UtcNow);

        // When
        var applied = await NotifyAsync(server, "fake", first, notification);
        var repeated = await NotifyAsync(server, "fake", first, notification);
        var forged = await NotifyAsync(server, "fake", first, notification with { Body = notification.Body + " " });
        var elsewhere = await NotifyAsync(server, "other", first, notification);

        // Then
        Assert.Equal((HttpStatusCode.OK, HttpStatusCode.OK), (applied.StatusCode, repeated.StatusCode));
        Assert.Equal((HttpStatusCode.BadRequest, HttpStatusCode.NotFound), (forged.StatusCode, elsewhere.StatusCode));
        Assert.Equal(CheckoutState.Paid, (await StoredAsync(server, checkout)).State);

        await using var scope = server.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var kept = await context.CompanyNotifications.AsNoTracking().Where(x => x.PaymentAccountId == first.Id)
            .ToListAsync(Token);
        Assert.NotNull(Assert.Single(kept).AppliedAt);
        Assert.Equal(1, await context.Events.CountAsync(x => x.SellerId == checkout.SellerId &&
                                                               x.Type == EventTypes.CheckoutPaid, Token));
    }

    [FunctionalFact]
    public async Task GivenTheFirstCardAccountFails_WhenTheCustomerEntersTheCardAgain_ThenTheSecondAccountIsPaid()
    {
        // Given
        var server = Server();
        var (checkout, first, second) = await CheckoutAsync(server);
        First.Script(GatewayOperations.ConfirmCard,
            GatewayResult<CardConfirmation>.Unavailable("down", outcomeUnknown: false));
        var failed = await EnterAndPayAsync(server, checkout);

        // When
        var entry = await SendAsync(server, HttpMethod.Post, $"/api/checkouts/{checkout.PublicId}/card-entry");
        var paid = await SendAsync(server, HttpMethod.Post, $"/api/checkouts/{checkout.PublicId}/payments",
            new { entryToken = Card });

        // Then (AF-06)
        Assert.Equal(HttpStatusCode.ServiceUnavailable, failed.StatusCode);
        Assert.Equal("other", (await entry.Content.ReadFromJsonAsync<JsonElement>(Token)).GetProperty("data")
            .GetProperty("cardEntry").GetProperty("company").GetString());
        Assert.Equal(HttpStatusCode.OK, paid.StatusCode);
        var stored = await StoredAsync(server, checkout);
        Assert.Equal((CheckoutState.Paid, second.Id), (stored.State, stored.PaymentAccountId));
        Assert.Equal([first.Id], stored.FailedAccountIds);
    }

    [FunctionalFact]
    public async Task GivenAnUnknownOutcome_WhenTheSettleJobRunsAfterTheSearchDelay_ThenThePaymentFoundCompletesIt()
    {
        // Given
        var server = Server();
        var (checkout, _, _) = await CheckoutAsync(server);
        First.ScriptActedButUnknown(GatewayOperations.ConfirmCard);
        var waiting = await EnterAndPayAsync(server, checkout);
        var later = new FakeTimeProvider(DateTimeOffset.UtcNow + SettlePaymentsJob.SearchDelay);

        // When
        await using (var scope = server.Services.CreateAsyncScope())
        {
            await new SettlePaymentsJob(scope.ServiceProvider.GetRequiredService<CheckoutPayments>(),
                scope.ServiceProvider.GetRequiredService<Renewals>(), later,
                NullLogger<SettlePaymentsJob>.Instance).RunAsync(Token);
        }

        // Then (AF-16)
        Assert.Equal(HttpStatusCode.Accepted, waiting.StatusCode);
        var stored = await StoredAsync(server, checkout);
        Assert.Equal((CheckoutState.Paid, SubscriptionState.Active), (stored.State, stored.Subscription!.State));
    }

    [FunctionalFact]
    public async Task GivenACheckoutThatExpiredWaitingOnTheBank_WhenItsPaymentIsConfirmedLate_ThenThePaymentIsOwedBack()
    {
        // Given (UC-25)
        var server = Server();
        var (checkout, first, _) = await CheckoutAsync(server);
        First.Script(GatewayOperations.ConfirmCard, GatewayResult<CardConfirmation>.NeedsCustomer("pi_secret"));
        await EnterAndPayAsync(server, checkout);
        var waiting = await StoredAsync(server, checkout);
        var later = new FakeTimeProvider(DateTimeOffset.UtcNow.AddHours(3));

        await using (var scope = server.Services.CreateAsyncScope())
        {
            await new ExpireCheckoutsJob(scope.ServiceProvider.GetRequiredService<CheckoutPages>(),
                scope.ServiceProvider.GetRequiredService<CheckoutEndings>(), later,
                NullLogger<ExpireCheckoutsJob>.Instance).RunAsync(Token);
        }

        First.CompleteCustomerStep(waiting.ConfirmationId!, true);
        var payment = await QueryDatabaseAsync(server, context => context.Payments.AsNoTracking()
            .SingleAsync(x => x.BillId == waiting.BillId, Token));
        var reference = payment.CompanyReference ?? "pi_late";

        // When (AF-06)
        var applied = await NotifyAsync(server, "fake", first, First.Notify(GatewayEventTypes.PaymentSucceeded,
            reference, payment.PublicId.ToString(), DateTimeOffset.UtcNow));

        // Then (FR-CK-30)
        Assert.Equal(HttpStatusCode.OK, applied.StatusCode);
        Assert.Equal(CheckoutState.Expired, (await StoredAsync(server, checkout)).State);
        await using var read = server.Services.CreateAsyncScope();
        var context = read.ServiceProvider.GetRequiredService<AppDbContext>();
        var settled = await context.Payments.AsNoTracking().Include(x => x.Bill)
            .SingleAsync(x => x.Id == payment.Id, Token);
        Assert.Equal((PaymentState.Succeeded, BillState.Void), (settled.State, settled.Bill.State));
        Assert.NotNull(settled.RefundDueAt);
        Assert.Equal([EventTypes.CheckoutExpired], await context.Events.AsNoTracking()
            .Where(x => x.SellerId == checkout.SellerId).Select(x => x.Type).ToListAsync(Token));
    }
}
