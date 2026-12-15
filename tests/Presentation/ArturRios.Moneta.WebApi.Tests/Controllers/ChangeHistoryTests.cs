using System.Net;
using System.Text.Json;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.WebApi.Tests.Support;
using ArturRios.Util.Test.Attributes;
using ArturRios.Util.Test.Functional;

namespace ArturRios.Moneta.WebApi.Tests.Controllers;

/// <summary>UC-44 against PostgreSQL: a member's subscription change shows in the seller's change history.</summary>
public class ChangeHistoryTests(FunctionalFixture fixture) : SubscriptionShopTest(fixture)
{
    [FunctionalFact]
    public async Task GivenAnAdminCancelingASubscription_WhenTheHistoryIsReviewed_ThenTheCancellationIsListed()
    {
        var server = Server();
        var shop = await SubscribeAsync(server);
        var admin = await MemberAsync(server, shop.Seller, MemberRole.Admin);
        var path = $"/api/sellers/{shop.Seller.PublicId}";
        var canceled = await SendAsync(server, HttpMethod.Post,
            $"{path}/subscriptions/{shop.Subscription.PublicId}/cancel", admin);

        var history = await SendAsync(server, HttpMethod.Get, $"{path}/history?kind=subscription", admin);
        var unknown = await SendAsync(server, HttpMethod.Get, $"{path}/history?kind=Invoice", admin);
        var stranger = await SendAsync(server, HttpMethod.Get, $"{path}/history", Fixture.IssueToken(Guid.NewGuid()));

        Assert.Equal((HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.BadRequest, HttpStatusCode.NotFound),
            (canceled.StatusCode, history.StatusCode, unknown.StatusCode, stranger.StatusCode));
        var data = (await BodyAsync(history)).GetProperty("data");
        var entry = Assert.Single(data.GetProperty("entries").EnumerateArray());
        Assert.Equal(("Subscription", shop.Subscription.PublicId), (entry.GetProperty("recordKind").GetString(),
            entry.GetProperty("recordId").GetGuid()));
        Assert.True(JsonDocument.Parse(entry.GetProperty("after").GetString()!).RootElement
            .GetProperty("cancelAtPeriodEnd").GetBoolean());
        Assert.NotNull(entry.GetProperty("actorEmail").GetString());
        Assert.False(data.GetProperty("more").GetBoolean());
    }
}
