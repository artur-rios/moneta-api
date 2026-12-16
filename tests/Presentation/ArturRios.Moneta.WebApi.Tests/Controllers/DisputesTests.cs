using System.Net;
using ArturRios.Billing.Gateway;
using ArturRios.Moneta.Data.Configuration;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.WebApi.Tests.Support;
using ArturRios.Util.Test.Attributes;
using Microsoft.EntityFrameworkCore;

namespace ArturRios.Moneta.WebApi.Tests.Controllers;

/// <summary>
///     UC-35 against PostgreSQL: the company opens a dispute on a subscription's first payment, a member sees it, and its
///     loss suspends the subscription.
/// </summary>
public class DisputesTests(FunctionalFixture fixture) : SubscriptionShopTest(fixture)
{
    [FunctionalFact]
    public async Task GivenADisputedSubscriptionPayment_WhenItIsOpenedThenLost_ThenMembersSeeItAndTheSubscriptionIsSuspended()
    {
        // Given
        var server = Server();
        var shop = await SubscribeAsync(server);
        var token = await MemberAsync(server, shop.Seller, MemberRole.Viewer);
        var payment = await QueryDatabaseAsync(server, (AppDbContext context) => context.Payments.AsNoTracking()
            .SingleAsync(x => x.Bill.CustomerId == shop.Subscription.CustomerId &&
                              x.State == PaymentState.Succeeded, Token));
        var path = $"/api/sellers/{shop.Seller.PublicId}/disputes";

        // When (steps 1 to 5)
        var opened = await NotifyAsync(server, shop,
            Company.Notify(GatewayEventTypes.DisputeOpened, payment.CompanyReference!, null, DateTimeOffset.UtcNow));
        var listed = await SendAsync(server, HttpMethod.Get, path, token);

        // Then
        Assert.Equal((HttpStatusCode.OK, HttpStatusCode.OK), (opened.StatusCode, listed.StatusCode));
        var dispute = (await BodyAsync(listed)).GetProperty("data").GetProperty("disputes")[0];
        Assert.Equal(("Open", payment.PublicId.ToString(), payment.Amount),
            (dispute.GetProperty("state").GetString(), dispute.GetProperty("paymentId").GetString(),
                dispute.GetProperty("amount").GetInt64()));

        // When (steps 6 and 7)
        var closed = await NotifyAsync(server, shop,
            Company.Notify(GatewayEventTypes.DisputeClosed, payment.CompanyReference!, null, DateTimeOffset.UtcNow,
                GatewayDisputeOutcomes.Lost));
        var relisted = await SendAsync(server, HttpMethod.Get, path, token);

        // Then
        Assert.Equal((HttpStatusCode.OK, HttpStatusCode.OK), (closed.StatusCode, relisted.StatusCode));
        Assert.Equal("Lost", (await BodyAsync(relisted)).GetProperty("data").GetProperty("disputes")[0]
            .GetProperty("state").GetString());
        var subscription = await QueryDatabaseAsync(server, (AppDbContext context) => context.Subscriptions
            .AsNoTracking().SingleAsync(x => x.Id == shop.Subscription.Id, Token));
        Assert.Equal(SubscriptionState.Suspended, subscription.State);
        var types = await QueryDatabaseAsync(server, (AppDbContext context) => context.Events.AsNoTracking()
            .Where(x => x.SellerId == shop.Seller.Id).Select(x => x.Type).ToListAsync(Token));
        Assert.Contains(EventTypes.DisputeOpened, types);
        Assert.Contains(EventTypes.DisputeClosed, types);
        Assert.Contains(EventTypes.SubscriptionSuspended, types);
    }

    [FunctionalFact]
    public async Task GivenSomeoneOutsideTheSeller_WhenTheyListItsDisputes_ThenTheApiAnswers404()
    {
        // Given
        var server = Server();
        var mine = await SubscribeAsync(server);
        var theirs = await SubscribeAsync(server);
        var token = await MemberAsync(server, mine.Seller, MemberRole.Owner);

        // When (AF-01 of the seller area)
        var listed = await SendAsync(server, HttpMethod.Get, $"/api/sellers/{theirs.Seller.PublicId}/disputes", token);

        // Then
        Assert.Equal(HttpStatusCode.NotFound, listed.StatusCode);
    }
}
