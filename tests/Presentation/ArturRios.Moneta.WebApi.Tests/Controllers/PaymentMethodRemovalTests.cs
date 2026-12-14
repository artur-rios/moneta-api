using System.Net;
using ArturRios.Billing.Gateway;
using ArturRios.Moneta.Data.Configuration;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.WebApi.Tests.Support;
using ArturRios.Util.Test.Attributes;
using Microsoft.EntityFrameworkCore;

namespace ArturRios.Moneta.WebApi.Tests.Controllers;

/// <summary>UC-32 against PostgreSQL: a customer removes a saved card; UC-31 AF-11: its company updates one.</summary>
public class PaymentMethodRemovalTests(FunctionalFixture fixture) : SubscriptionShopTest(fixture)
{
    [FunctionalFact]
    public async Task GivenTheDefaultCard_WhenTheCustomerRemovesIt_ThenItIsGoneAndTheSubscriptionHasNoMethod()
    {
        // Given
        var server = Server();
        var shop = await SubscribeAsync(server);
        var session = await SignInAsync(server, shop.Subscription.CustomerId);
        var card = await QueryDatabaseAsync(server, (AppDbContext context) => context.PaymentMethods.AsNoTracking()
            .SingleAsync(x => x.CustomerId == shop.Subscription.CustomerId, Token));

        // When (steps 1 to 4)
        var removed = await SendAsync(server, HttpMethod.Delete, $"/api/customer-area/payment-methods/{card.PublicId}",
            session);
        var listed = await SendAsync(server, HttpMethod.Get, "/api/customer-area/payment-methods", session);
        var again = await SendAsync(server, HttpMethod.Delete, $"/api/customer-area/payment-methods/{card.PublicId}",
            session);

        // Then
        Assert.Equal(HttpStatusCode.OK, removed.StatusCode);
        Assert.Equal(0, (await BodyAsync(listed)).GetProperty("data").GetArrayLength());
        Assert.Equal(HttpStatusCode.NotFound, again.StatusCode);
        var stored = await QueryDatabaseAsync(server, (AppDbContext context) => context.PaymentMethods.AsNoTracking()
            .SingleAsync(x => x.Id == card.Id, Token));
        Assert.Equal((SavedMethodState.Removed, false), (stored.State, stored.RemovalDue));
        var subscription = await QueryDatabaseAsync(server, (AppDbContext context) => context.Subscriptions
            .AsNoTracking().SingleAsync(x => x.Id == shop.Subscription.Id, Token));
        Assert.Null(subscription.DefaultMethodId);
    }

    [FunctionalFact]
    public async Task GivenAnotherCustomersCard_WhenACustomerSessionRemovesIt_ThenTheApiAnswers404()
    {
        var server = Server();
        var mine = await SubscribeAsync(server);
        var theirs = await SubscribeAsync(server);
        var session = await SignInAsync(server, mine.Subscription.CustomerId);
        var card = await QueryDatabaseAsync(server, (AppDbContext context) => context.PaymentMethods.AsNoTracking()
            .SingleAsync(x => x.CustomerId == theirs.Subscription.CustomerId, Token));

        var removed = await SendAsync(server, HttpMethod.Delete, $"/api/customer-area/payment-methods/{card.PublicId}",
            session);

        Assert.Equal(HttpStatusCode.NotFound, removed.StatusCode);
    }

    [FunctionalFact]
    public async Task GivenTheCompanyUpdatedTheSavedCard_WhenItsNotificationArrives_ThenTheCustomerSeesTheNewCard()
    {
        // Given
        var server = Server();
        var shop = await SubscribeAsync(server);
        var session = await SignInAsync(server, shop.Subscription.CustomerId);
        var card = await QueryDatabaseAsync(server, (AppDbContext context) => context.PaymentMethods.AsNoTracking()
            .SingleAsync(x => x.CustomerId == shop.Subscription.CustomerId, Token));
        Company.HoldSavedMethod(new SavedMethod
        {
            Token = card.Token,
            CustomerToken = card.CompanyCustomerToken,
            Brand = "visa",
            Last4 = "1881",
            ExpiryMonth = 3,
            ExpiryYear = 2031,
            IssuerCountry = "BR"
        });

        // When (UC-31 AF-11)
        var notified = await NotifyAsync(server, shop,
            Company.Notify(GatewayEventTypes.MethodUpdated, card.Token, null, DateTimeOffset.UtcNow));
        var listed = await SendAsync(server, HttpMethod.Get, "/api/customer-area/payment-methods", session);

        // Then
        Assert.Equal(HttpStatusCode.OK, notified.StatusCode);
        var shown = (await BodyAsync(listed)).GetProperty("data")[0];
        Assert.Equal(("1881", "2031-03"),
            (shown.GetProperty("cardLast4").GetString(), shown.GetProperty("cardExpiry").GetString()));
        var stored = await QueryDatabaseAsync(server, (AppDbContext context) => context.PaymentMethods.AsNoTracking()
            .SingleAsync(x => x.Id == card.Id, Token));
        Assert.Equal((SavedMethodState.Usable, "1881", "2031-03"), (stored.State, stored.CardLast4, stored.CardExpiry));
    }
}
