using System.Net;
using ArturRios.Moneta.Data.Configuration;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.WebApi.Tests.Support;
using ArturRios.Util.Test.Attributes;
using ArturRios.Util.Test.Functional;
using Microsoft.EntityFrameworkCore;

namespace ArturRios.Moneta.WebApi.Tests.Controllers;

/// <summary>
///     UC-29 against PostgreSQL: the customer, the seller's app and a member cancel a subscription bought at a real
///     checkout, or undo the cancellation.
/// </summary>
public class SubscriptionCancellationsTests(FunctionalFixture fixture) : SubscriptionShopTest(fixture)
{
    private static Task<int> EmailsAsync(WebApiHost<Program> server, Subscription subscription) =>
        QueryDatabaseAsync(server, async (AppDbContext context) =>
        {
            var email = await context.Customers.AsNoTracking().Where(x => x.Id == subscription.CustomerId)
                .Select(x => x.Email).SingleAsync(Token);

            return await context.OutgoingEmails.AsNoTracking().CountAsync(x => x.To == email, Token);
        });

    [FunctionalFact]
    public async Task GivenACustomerSession_WhenItCancelsWithNoBodyAndUndoes_ThenItIsCanceledAtPeriodEndThenRenewsAgain()
    {
        // Given
        var server = Server();
        var shop = await SubscribeAsync(server);
        var session = await SignInAsync(server, shop.Subscription.CustomerId);
        var path = $"/api/customer-area/subscriptions/{shop.Subscription.PublicId}";

        // When (steps 1, 2 and 5)
        var canceled = await SendAsync(server, HttpMethod.Post, $"{path}/cancel", session);
        var flagged = await ReadAsync(server, shop.Subscription);
        var undone = await SendAsync(server, HttpMethod.Post, $"{path}/uncancel", session);
        var again = await SendAsync(server, HttpMethod.Post, $"{path}/uncancel", session);

        // Then
        Assert.Equal(HttpStatusCode.OK, canceled.StatusCode);
        var data = (await BodyAsync(canceled)).GetProperty("data").GetProperty("subscription");
        Assert.True(data.GetProperty("cancelAtPeriodEnd").GetBoolean());
        Assert.Equal("Active", data.GetProperty("state").GetString());
        Assert.True(flagged.CancelAtPeriodEnd);
        Assert.Equal(HttpStatusCode.OK, undone.StatusCode);
        Assert.False((await ReadAsync(server, shop.Subscription)).CancelAtPeriodEnd);
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
    }

    [FunctionalFact]
    public async Task GivenTheApp_WhenItCancelsAtOnceWithItsIdempotencyKey_ThenTheSubscriptionEndsAndTheCustomerIsEmailed()
    {
        var server = Server();
        var shop = await SubscribeAsync(server);
        var path = $"/api/v1/subscriptions/{shop.Subscription.PublicId}/cancel";
        var emailsBefore = await EmailsAsync(server, shop.Subscription);

        var first = await SendAsync(server, HttpMethod.Post, path, shop.Key, new { timing = "Immediately" }, "end-1");
        var repeat = await SendAsync(server, HttpMethod.Post, path, shop.Key, new { timing = "Immediately" }, "end-1");
        var later = await SendAsync(server, HttpMethod.Post, path, shop.Key, new { timing = "Immediately" }, "end-2");

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal("Canceled", (await BodyAsync(first)).GetProperty("data").GetProperty("state").GetString());
        Assert.Equal(HttpStatusCode.OK, repeat.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, later.StatusCode);
        var subscription = await ReadAsync(server, shop.Subscription);
        Assert.Equal(SubscriptionState.Canceled, subscription.State);
        Assert.NotNull(subscription.CanceledAt);
        Assert.Equal(emailsBefore + 1, await EmailsAsync(server, shop.Subscription));
    }

    [FunctionalFact]
    public async Task GivenAnotherSellersKey_WhenItCancels_ThenItIsAsIfTheSubscriptionDidNotExist()
    {
        var server = Server();
        var mine = await SubscribeAsync(server);
        var theirs = await SubscribeAsync(server);

        var canceled = await SendAsync(server, HttpMethod.Post,
            $"/api/v1/subscriptions/{mine.Subscription.PublicId}/cancel", theirs.Key, new { }, "end-3");

        Assert.Equal(HttpStatusCode.NotFound, canceled.StatusCode);
        Assert.False((await ReadAsync(server, mine.Subscription)).CancelAtPeriodEnd);
    }

    [FunctionalFact]
    public async Task GivenAnAdmin_WhenTheyCancelAtPeriodEndAndUndo_ThenEachApplies()
    {
        var server = Server();
        var shop = await SubscribeAsync(server);
        var token = await MemberAsync(server, shop.Seller, MemberRole.Admin);
        var path = $"/api/sellers/{shop.Seller.PublicId}/subscriptions/{shop.Subscription.PublicId}";

        var canceled = await SendAsync(server, HttpMethod.Post, $"{path}/cancel", token,
            new { timing = "AtPeriodEnd" });
        var flagged = (await ReadAsync(server, shop.Subscription)).CancelAtPeriodEnd;
        var undone = await SendAsync(server, HttpMethod.Post, $"{path}/uncancel", token);

        Assert.Equal(HttpStatusCode.OK, canceled.StatusCode);
        Assert.True(flagged);
        Assert.Equal(HttpStatusCode.OK, undone.StatusCode);
        Assert.False((await ReadAsync(server, shop.Subscription)).CancelAtPeriodEnd);
    }

    [FunctionalFact]
    public async Task GivenAViewer_WhenTheyCancel_ThenTheyAreRefusedWith403()
    {
        var server = Server();
        var shop = await SubscribeAsync(server);
        var token = await MemberAsync(server, shop.Seller, MemberRole.Viewer);

        var canceled = await SendAsync(server, HttpMethod.Post,
            $"/api/sellers/{shop.Seller.PublicId}/subscriptions/{shop.Subscription.PublicId}/cancel", token,
            new { timing = "Immediately" });

        Assert.Equal(HttpStatusCode.Forbidden, canceled.StatusCode);
        Assert.Equal(SubscriptionState.Active, (await ReadAsync(server, shop.Subscription)).State);
    }
}
