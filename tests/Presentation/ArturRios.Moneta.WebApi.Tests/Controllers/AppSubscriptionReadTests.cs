using System.Net;
using ArturRios.Moneta.WebApi.Tests.Support;
using ArturRios.Util.Test.Attributes;
using ArturRios.Util.Test.Functional;

namespace ArturRios.Moneta.WebApi.Tests.Controllers;

/// <summary>
///     The App API's subscription read (§5.9, FR-EV-13) against PostgreSQL: an app reads its seller's subscription,
///     with whether it gives access, and nothing of another seller's.
/// </summary>
public class AppSubscriptionReadTests(FunctionalFixture fixture) : SubscriptionShopTest(fixture)
{
    [FunctionalFact]
    public async Task GivenTheAppsKey_WhenItReadsItsSellersSubscription_ThenItGetsTheSubscription()
    {
        // Given
        var server = Server();
        var shop = await SubscribeAsync(server);

        // When
        var read = await SendAsync(server, HttpMethod.Get, $"/api/v1/subscriptions/{shop.Subscription.PublicId}",
            shop.Key);

        // Then
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        var data = (await BodyAsync(read)).GetProperty("data");
        Assert.Equal(shop.Subscription.PublicId, data.GetProperty("id").GetGuid());
        Assert.Equal("Active", data.GetProperty("state").GetString());
        Assert.True(data.GetProperty("givesAccess").GetBoolean());
    }

    [FunctionalFact]
    public async Task GivenAnotherSellersKeyOrNone_WhenItReadsTheSubscription_ThenItIsRefused()
    {
        // Given
        var server = Server();
        var mine = await SubscribeAsync(server);
        var theirs = await SubscribeAsync(server);
        var path = $"/api/v1/subscriptions/{mine.Subscription.PublicId}";

        // When
        var other = await SendAsync(server, HttpMethod.Get, path, theirs.Key);
        var anonymous = await SendAsync(server, HttpMethod.Get, path, null);

        // Then
        Assert.Equal(HttpStatusCode.NotFound, other.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
    }
}
