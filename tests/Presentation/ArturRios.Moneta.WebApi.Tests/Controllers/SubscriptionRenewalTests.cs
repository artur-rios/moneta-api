using System.Net.Http.Json;
using System.Text.Json;
using ArturRios.Billing.Gateway;
using ArturRios.Billing.Testing;
using ArturRios.Data.Relational.Core.Interfaces;
using ArturRios.Moneta.Command.Handlers;
using ArturRios.Moneta.Command.Jobs;
using ArturRios.Moneta.Data.Configuration;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Shared.Apps;
using ArturRios.Moneta.Shared.Data;
using ArturRios.Moneta.Shared.Email;
using ArturRios.Moneta.Shared.Links;
using ArturRios.Moneta.Shared.Payments;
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

/// <summary>UC-26 against PostgreSQL: a subscription paid at a checkout is renewed by the scheduler.</summary>
public class SubscriptionRenewalTests(FunctionalFixture fixture) : FunctionalTest(fixture)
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

    private FakePaymentGateway Gateway => (FakePaymentGateway)_fake.Create(new Dictionary<string, string>
    {
        [FakePaymentGatewayFactory.AccountField] = _account
    }).Value!;

    /// <summary>A seller with one card account, and a checkout for its monthly plan, paid with a saved card.</summary>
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
            .Include(x => x.DefaultMethod).SingleAsync(x => x.SellerId == seller.Id, Token));
    }

    /// <summary>The scope's renewals, at <paramref name="clock" />'s time.</summary>
    private static Renewals RenewalsAt(IServiceProvider services, TimeProvider clock) => new(
        services.GetRequiredService<IAsyncRepository<Subscription, long>>(),
        services.GetRequiredService<IAsyncRepository<Bill, long>>(),
        services.GetRequiredService<IAsyncRepository<Payment, long>>(),
        services.GetRequiredService<IAsyncRepository<OutgoingEmail, long>>(),
        services.GetRequiredService<IPaymentGateways>(),
        services.GetRequiredService<IEventRecorder>(),
        services.GetRequiredService<IEmailOutbox>(),
        services.GetRequiredService<IUiLinks>(),
        services.GetRequiredService<ITransactions>(),
        clock,
        new SubscriptionChanges(services.GetRequiredService<IAsyncRepository<Subscription, long>>(),
            services.GetRequiredService<IAsyncRepository<Bill, long>>(),
            services.GetRequiredService<IAsyncRepository<Payment, long>>(),
            services.GetRequiredService<IAsyncRepository<Price, long>>(),
            services.GetRequiredService<IAsyncRepository<Coupon, long>>(),
            services.GetRequiredService<IPaymentGateways>(),
            services.GetRequiredService<IEventRecorder>(),
            services.GetRequiredService<ITransactions>(),
            clock));

    private static async Task RunAsync(WebApiHost<Program> server, TimeProvider clock)
    {
        await using var scope = server.Services.CreateAsyncScope();
        await new RenewSubscriptionsJob(RenewalsAt(scope.ServiceProvider, clock), clock,
            NullLogger<RenewSubscriptionsJob>.Instance).RunAsync(Token);
    }

    private static Task<List<string>> EventsAsync(WebApiHost<Program> server, long sellerId) =>
        QueryDatabaseAsync(server, context => context.Events.AsNoTracking().Where(x => x.SellerId == sellerId)
            .OrderBy(x => x.Id).Select(x => x.Type).ToListAsync(Token));

    [FunctionalFact]
    public async Task GivenAPaidSubscriptionWhosePeriodEnded_WhenTheSchedulerRuns_ThenItsSavedCardPaysTheNextPeriod()
    {
        // Given
        var server = Server();
        var subscription = await SubscribeAsync(server);
        Assert.NotNull(subscription.DefaultMethod);
        var later = new FakeTimeProvider(subscription.CurrentPeriodEnd.AddMinutes(1));

        // When
        await RunAsync(server, later);

        // Then
        var renewed = await QueryDatabaseAsync(server, context => context.Subscriptions.AsNoTracking()
            .SingleAsync(x => x.Id == subscription.Id, Token));
        var bill = await QueryDatabaseAsync(server, context => context.Bills.AsNoTracking()
            .SingleAsync(x => x.SubscriptionId == subscription.Id && x.Reason == BillReason.Renewal, Token));
        var payment = await QueryDatabaseAsync(server, context => context.Payments.AsNoTracking()
            .SingleAsync(x => x.BillId == bill.Id, Token));
        Assert.Equal((BillState.Paid, 1000L), (bill.State, bill.Total));
        Assert.Equal((PaymentState.Succeeded, subscription.DefaultMethodId), (payment.State, payment.PaymentMethodId));
        Assert.Equal((SubscriptionState.Active, subscription.CurrentPeriodEnd, bill.PeriodEnd!.Value),
            (renewed.State, renewed.CurrentPeriodStart, renewed.CurrentPeriodEnd));
        Assert.Equal([EventTypes.CheckoutPaid, EventTypes.SubscriptionCreated, EventTypes.BillPaid,
            EventTypes.SubscriptionRenewed], await EventsAsync(server, subscription.SellerId));
        Assert.Single(Gateway.Calls, x => x.Operation == GatewayOperations.ChargeSavedMethod);
    }

    [FunctionalFact]
    public async Task GivenTwoInstancesReachTheSameSubscription_WhenBothRenewIt_ThenOnlyOneBillsAndChargesIt()
    {
        // Given (AF-09)
        var server = Server();
        var subscription = await SubscribeAsync(server);
        var later = new FakeTimeProvider(subscription.CurrentPeriodEnd.AddMinutes(1));
        await using var first = server.Services.CreateAsyncScope();
        await using var second = server.Services.CreateAsyncScope();
        var one = RenewalsAt(first.ServiceProvider, later);
        var other = RenewalsAt(second.ServiceProvider, later);
        var seenByOne = Assert.Single(await one.DueAsync(later.GetUtcNow(), 100, Token),
            x => x.Id == subscription.Id);
        var seenByOther = Assert.Single(await other.DueAsync(later.GetUtcNow(), 100, Token),
            x => x.Id == subscription.Id);

        // When
        var renewedByOne = await one.RenewAsync(seenByOne, Token);
        var renewedByOther = await other.RenewAsync(seenByOther, Token);

        // Then
        Assert.True(renewedByOne);
        Assert.False(renewedByOther);
        Assert.Equal(1, await QueryDatabaseAsync(server, context => context.Bills
            .CountAsync(x => x.SubscriptionId == subscription.Id && x.Reason == BillReason.Renewal, Token)));
        Assert.Single(Gateway.Calls, x => x.Operation == GatewayOperations.ChargeSavedMethod);
    }

    [FunctionalFact]
    public async Task GivenTheSavedCardIsDeclined_WhenTheSchedulerRuns_ThenTheSubscriptionIsPastDueAndThePayLinkIsQueued()
    {
        // Given (AF-01)
        var server = Server();
        var subscription = await SubscribeAsync(server);
        Gateway.Script(GatewayOperations.ChargeSavedMethod, GatewayResult<GatewayPayment>.Declined("card_declined"));
        var later = new FakeTimeProvider(subscription.CurrentPeriodEnd.AddMinutes(1));

        // When
        await RunAsync(server, later);

        // Then
        var state = await QueryDatabaseAsync(server, context => context.Subscriptions.AsNoTracking()
            .Where(x => x.Id == subscription.Id).Select(x => x.State).SingleAsync(Token));
        Assert.Equal(SubscriptionState.PastDue, state);
        Assert.Equal([EventTypes.CheckoutPaid, EventTypes.SubscriptionCreated, EventTypes.PaymentFailed,
            EventTypes.SubscriptionPastDue], await EventsAsync(server, subscription.SellerId));
        Assert.Equal(1, await QueryDatabaseAsync(server, context => context.OutgoingEmails
            .CountAsync(x => x.To == _email, Token)));
    }

    // UC-27.

    private static Task<SubscriptionState> StateAsync(WebApiHost<Program> server, long subscriptionId) =>
        QueryDatabaseAsync(server, context => context.Subscriptions.AsNoTracking()
            .Where(x => x.Id == subscriptionId).Select(x => x.State).SingleAsync(Token));

    private static Task<Bill> RenewalBillAsync(WebApiHost<Program> server, long subscriptionId) =>
        QueryDatabaseAsync(server, context => context.Bills.AsNoTracking()
            .SingleAsync(x => x.SubscriptionId == subscriptionId && x.Reason == BillReason.Renewal, Token));

    [FunctionalFact]
    public async Task GivenADeclinedRenewal_WhenItsRetrySuspensionAndEndComeDue_ThenItIsSuspendedThenCanceled()
    {
        // Given
        var server = Server();
        var subscription = await SubscribeAsync(server);
        Gateway.Script(GatewayOperations.ChargeSavedMethod, GatewayResult<GatewayPayment>.Declined("card_declined"));
        var failedAt = subscription.CurrentPeriodEnd.AddMinutes(1);
        await RunAsync(server, new FakeTimeProvider(failedAt));
        var bill = await RenewalBillAsync(server, subscription.Id);
        Assert.Equal((1, failedAt.AddDays(1)), (bill.Attempts, bill.NextRetryAt!.Value));

        // When
        Gateway.Script(GatewayOperations.ChargeSavedMethod, GatewayResult<GatewayPayment>.Declined("card_declined"));
        await RunAsync(server, new FakeTimeProvider(failedAt.AddDays(1)));
        var retried = await RenewalBillAsync(server, subscription.Id);

        foreach (var day in new[] { 3, 7 })
        {
            Gateway.Script(GatewayOperations.ChargeSavedMethod,
                GatewayResult<GatewayPayment>.Declined("card_declined"));
            await RunAsync(server, new FakeTimeProvider(failedAt.AddDays(day)));
        }

        var suspendedAt = bill.DueAt.AddDays(14);
        await RunAsync(server, new FakeTimeProvider(suspendedAt));
        var suspended = await StateAsync(server, subscription.Id);
        await RunAsync(server, new FakeTimeProvider(suspendedAt.AddDays(30)));

        // Then
        Assert.Equal((2, failedAt.AddDays(3)), (retried.Attempts, retried.NextRetryAt!.Value));
        Assert.Equal(SubscriptionState.Suspended, suspended);
        Assert.Equal(SubscriptionState.Canceled, await StateAsync(server, subscription.Id));
        Assert.Equal(BillState.Void, (await RenewalBillAsync(server, subscription.Id)).State);
        Assert.Equal([1, 2, 3, 4], await QueryDatabaseAsync(server, context => context.Payments
            .Where(x => x.BillId == bill.Id).Select(x => x.Attempt).OrderBy(x => x).ToListAsync(Token)));
        Assert.Equal([EventTypes.CheckoutPaid, EventTypes.SubscriptionCreated, EventTypes.PaymentFailed,
            EventTypes.SubscriptionPastDue, EventTypes.PaymentFailed, EventTypes.PaymentFailed,
            EventTypes.PaymentFailed, EventTypes.SubscriptionSuspended,
            EventTypes.SubscriptionCanceled], await EventsAsync(server, subscription.SellerId));
        Assert.Equal(3, await QueryDatabaseAsync(server, context => context.OutgoingEmails
            .CountAsync(x => x.To == _email, Token)));
    }

    [FunctionalFact]
    public async Task GivenACardChargedInARetry_WhenAnotherInstanceChargesItInTheSameRetry_ThenTheDatabaseRefusesIt()
    {
        // Given
        var server = Server();
        var subscription = await SubscribeAsync(server);
        Gateway.Script(GatewayOperations.ChargeSavedMethod, GatewayResult<GatewayPayment>.Declined("card_declined"));
        var failedAt = subscription.CurrentPeriodEnd.AddMinutes(1);
        await RunAsync(server, new FakeTimeProvider(failedAt));
        Gateway.Script(GatewayOperations.ChargeSavedMethod, GatewayResult<GatewayPayment>.Declined("card_declined"));
        await RunAsync(server, new FakeTimeProvider(failedAt.AddDays(1)));
        await using var scope = server.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var bill = await context.Bills.Include(x => x.Seller).Include(x => x.Customer)
            .SingleAsync(x => x.SubscriptionId == subscription.Id && x.Reason == BillReason.Renewal, Token);
        var method = await context.PaymentMethods.Include(x => x.PaymentAccount)
            .SingleAsync(x => x.Id == subscription.DefaultMethodId, Token);

        // When
        context.Payments.Add(Payment.Charge(bill, method, 2, failedAt.AddDays(1)));
        var insert = () => context.SaveChangesAsync(Token);

        // Then
        await Assert.ThrowsAsync<DbUpdateException>(insert);
    }
}
