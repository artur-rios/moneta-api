using System.Net;
using ArturRios.Moneta.Data.Configuration;
using ArturRios.Moneta.WebApi.Tests.Support;
using ArturRios.Util.Test.Attributes;
using Microsoft.EntityFrameworkCore;

namespace ArturRios.Moneta.WebApi.Tests.Controllers;

/// <summary>UC-31 against PostgreSQL: a customer adds a card for their subscription and makes it the default.</summary>
public class PaymentMethodsTests(FunctionalFixture fixture) : SubscriptionShopTest(fixture)
{
    [FunctionalFact]
    public async Task GivenACustomerSession_WhenItAddsACardAndMakesItTheDefault_ThenTheSubscriptionChargesIt()
    {
        // Given
        var server = Server();
        var shop = await SubscribeAsync(server);
        var session = await SignInAsync(server, shop.Subscription.CustomerId);
        var first = await QueryDatabaseAsync(server, (AppDbContext context) => context.PaymentMethods.AsNoTracking()
            .SingleAsync(x => x.CustomerId == shop.Subscription.CustomerId, Token));

        // When (steps 1, 2, 5 and 6)
        var setup = await SendAsync(server, HttpMethod.Post, "/api/customer-area/payment-methods/setups", session,
            new { subscriptionId = shop.Subscription.PublicId });
        var setupId = (await BodyAsync(setup)).GetProperty("data").GetProperty("setup").GetProperty("id").GetGuid();
        var saved = await SendAsync(server, HttpMethod.Post, "/api/customer-area/payment-methods", session,
            new { setupId, entryToken = "tok_mastercard" });
        var cardId = (await BodyAsync(saved)).GetProperty("data").GetProperty("setup").GetProperty("method")
            .GetProperty("id").GetGuid();
        var listed = await SendAsync(server, HttpMethod.Get, "/api/customer-area/payment-methods", session);
        var chosen = await SendAsync(server, HttpMethod.Put,
            $"/api/customer-area/subscriptions/{shop.Subscription.PublicId}/methods", session,
            new { defaultMethodId = cardId, backupMethodId = first.PublicId });

        // Then
        Assert.Equal(HttpStatusCode.OK, setup.StatusCode);
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        Assert.Equal(2, (await BodyAsync(listed)).GetProperty("data").GetArrayLength());
        Assert.Equal(HttpStatusCode.OK, chosen.StatusCode);
        var subscription = await QueryDatabaseAsync(server, (AppDbContext context) => context.Subscriptions
            .AsNoTracking().Include(x => x.DefaultMethod).Include(x => x.BackupMethod)
            .SingleAsync(x => x.Id == shop.Subscription.Id, Token));
        Assert.Equal((cardId, first.PublicId),
            (subscription.DefaultMethod!.PublicId, subscription.BackupMethod!.PublicId));
    }

    [FunctionalFact]
    public async Task GivenAnotherCustomersSubscription_WhenACustomerSessionUsesIt_ThenItIsAsIfItDidNotExist()
    {
        var server = Server();
        var mine = await SubscribeAsync(server);
        var theirs = await SubscribeAsync(server);
        var session = await SignInAsync(server, mine.Subscription.CustomerId);
        var card = await QueryDatabaseAsync(server, (AppDbContext context) => context.PaymentMethods.AsNoTracking()
            .SingleAsync(x => x.CustomerId == mine.Subscription.CustomerId, Token));

        var setup = await SendAsync(server, HttpMethod.Post, "/api/customer-area/payment-methods/setups", session,
            new { subscriptionId = theirs.Subscription.PublicId });
        var chosen = await SendAsync(server, HttpMethod.Put,
            $"/api/customer-area/subscriptions/{theirs.Subscription.PublicId}/methods", session,
            new { defaultMethodId = card.PublicId });

        Assert.Equal(HttpStatusCode.NotFound, setup.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, chosen.StatusCode);
    }

    [FunctionalFact]
    public async Task GivenTheDefaultAsBackup_WhenMethodsAreChosen_ThenTheApiAnswers400()
    {
        var server = Server();
        var shop = await SubscribeAsync(server);
        var session = await SignInAsync(server, shop.Subscription.CustomerId);
        var card = await QueryDatabaseAsync(server, (AppDbContext context) => context.PaymentMethods.AsNoTracking()
            .SingleAsync(x => x.CustomerId == shop.Subscription.CustomerId, Token));

        var chosen = await SendAsync(server, HttpMethod.Put,
            $"/api/customer-area/subscriptions/{shop.Subscription.PublicId}/methods", session,
            new { defaultMethodId = card.PublicId, backupMethodId = card.PublicId });

        Assert.Equal(HttpStatusCode.BadRequest, chosen.StatusCode);
    }

    [FunctionalFact]
    public async Task GivenNoCustomerSession_WhenTheMethodsAreRead_ThenTheApiAnswers401()
    {
        var server = Server();

        var listed = await SendAsync(server, HttpMethod.Get, "/api/customer-area/payment-methods", null);

        Assert.Equal(HttpStatusCode.Unauthorized, listed.StatusCode);
    }
}
