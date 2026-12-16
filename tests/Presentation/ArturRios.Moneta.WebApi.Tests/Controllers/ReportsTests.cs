using System.Net;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.WebApi.Tests.Support;
using ArturRios.Util.Test.Attributes;
using ArturRios.Util.Test.Functional;

namespace ArturRios.Moneta.WebApi.Tests.Controllers;

/// <summary>UC-43 against PostgreSQL: members see what was charged, what failed and what is due.</summary>
public class ReportsTests(FunctionalFixture fixture) : SubscriptionShopTest(fixture)
{
    [FunctionalFact]
    public async Task GivenASubscription_WhenAViewerOpensTheReports_ThenItsPaymentAndRenewalShow()
    {
        var server = Server();
        var shop = await SubscribeAsync(server);
        var token = await MemberAsync(server, shop.Seller, MemberRole.Viewer);
        var path = $"/api/sellers/{shop.Seller.PublicId}/reports";
        var today = DateOnly.FromDateTime(DateTime.UtcNow);

        var charged = await SendAsync(server, HttpMethod.Get, $"{path}/charged?by=Month", token);
        var failures = await SendAsync(server, HttpMethod.Get, $"{path}/failures", token);
        var due = await SendAsync(server, HttpMethod.Get, $"{path}/due?from={today:yyyy-MM-dd}&to={today.AddDays(40):yyyy-MM-dd}", token);
        var invalid = await SendAsync(server, HttpMethod.Get,
            $"{path}/due?from={today:yyyy-MM-dd}&to={today.AddDays(-1):yyyy-MM-dd}", token);
        var stranger = await SendAsync(server, HttpMethod.Get, $"{path}/charged", Fixture.IssueToken(Guid.NewGuid()));

        Assert.Equal((HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.BadRequest,
                HttpStatusCode.NotFound),
            (charged.StatusCode, failures.StatusCode, due.StatusCode, invalid.StatusCode, stranger.StatusCode));
        var report = (await BodyAsync(charged)).GetProperty("data");
        var brl = Assert.Single(report.GetProperty("currencies").EnumerateArray());
        Assert.Equal(("BRL", "Month"), (brl.GetProperty("currency").GetString(), report.GetProperty("by").GetString()));
        Assert.True(brl.GetProperty("charged").GetInt64() > 0);
        Assert.Empty((await BodyAsync(failures)).GetProperty("data").GetProperty("failedPayments").EnumerateArray());
        var renewal = Assert.Single((await BodyAsync(due)).GetProperty("data").GetProperty("renewals")
            .EnumerateArray());
        Assert.Equal(shop.Subscription.PublicId, renewal.GetProperty("subscriptionId").GetGuid());
    }
}
