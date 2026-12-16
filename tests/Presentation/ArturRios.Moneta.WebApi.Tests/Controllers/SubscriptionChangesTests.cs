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
public class SubscriptionChangesTests(FunctionalFixture fixture) : SubscriptionShopTest(fixture)
{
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
