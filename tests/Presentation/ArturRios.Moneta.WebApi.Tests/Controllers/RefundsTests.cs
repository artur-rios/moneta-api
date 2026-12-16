using System.Net;
using ArturRios.Billing.Gateway;
using ArturRios.Billing.Testing;
using ArturRios.Moneta.Data.Configuration;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.WebApi.Tests.Support;
using ArturRios.Util.Test.Attributes;
using ArturRios.Util.Test.Functional;
using Microsoft.EntityFrameworkCore;

namespace ArturRios.Moneta.WebApi.Tests.Controllers;

/// <summary>UC-34 against PostgreSQL: an Owner or Admin refunds a subscription's first payment, in part, then the rest.</summary>
public class RefundsTests(FunctionalFixture fixture) : SubscriptionShopTest(fixture)
{
    private static Task<Payment> PaymentAsync(WebApiHost<Program> server, Shop shop) =>
        QueryDatabaseAsync(server, (AppDbContext context) => context.Payments.AsNoTracking()
            .SingleAsync(x => x.Bill.CustomerId == shop.Subscription.CustomerId &&
                              x.State == PaymentState.Succeeded, Token));

    private static Task<List<Refund>> RefundsAsync(WebApiHost<Program> server, Payment payment) =>
        QueryDatabaseAsync(server, (AppDbContext context) => context.Refunds.AsNoTracking()
            .Where(x => x.PaymentId == payment.Id).OrderBy(x => x.Id).ToListAsync(Token));

    private static string Path(Shop shop, Payment payment) =>
        $"/api/sellers/{shop.Seller.PublicId}/payments/{payment.PublicId}/refunds";

    [FunctionalFact]
    public async Task GivenAnAdmin_WhenTheyRefundPartThenTheRest_ThenBothAreRefundedAndNothingRemains()
    {
        // Given
        var server = Server();
        var shop = await SubscribeAsync(server);
        var token = await MemberAsync(server, shop.Seller, MemberRole.Admin);
        var payment = await PaymentAsync(server, shop);

        // When (steps 1 to 4)
        var part = await SendAsync(server, HttpMethod.Post, Path(shop, payment), token, new { amount = 400 });
        var rest = await SendAsync(server, HttpMethod.Post, Path(shop, payment), token);
        var again = await SendAsync(server, HttpMethod.Post, Path(shop, payment), token);

        // Then
        Assert.Equal((HttpStatusCode.Created, HttpStatusCode.Created, HttpStatusCode.BadRequest),
            (part.StatusCode, rest.StatusCode, again.StatusCode));
        var refund = (await BodyAsync(part)).GetProperty("data").GetProperty("refund");
        Assert.Equal((400L, "Succeeded"), (refund.GetProperty("amount").GetInt64(),
            refund.GetProperty("state").GetString()));
        var stored = await RefundsAsync(server, payment);
        Assert.Equal([400L, payment.Amount - 400], stored.Select(x => x.Amount));
        Assert.All(stored, x => Assert.Equal((RefundState.Succeeded, RefundKind.Seller), (x.State, x.Kind)));
    }

    [FunctionalFact]
    public async Task GivenTheCompanyConfirmsLater_WhenItsEventArrives_ThenTheRefundSucceeds()
    {
        // Given
        var server = Server();
        var shop = await SubscribeAsync(server);
        var token = await MemberAsync(server, shop.Seller, MemberRole.Owner);
        var payment = await PaymentAsync(server, shop);
        Company.Script(GatewayOperations.Refund, GatewayResult<GatewayRefund>.Succeeded(new GatewayRefund
        {
            RefundId = "re_later",
            PaymentId = payment.CompanyReference!,
            Amount = new Money(payment.Amount, "BRL"),
            State = GatewayRefundStates.Pending
        }));

        // When (step 4)
        var asked = await SendAsync(server, HttpMethod.Post, Path(shop, payment), token);
        var notified = await NotifyAsync(server, shop,
            Company.Notify(GatewayEventTypes.RefundSucceeded, "re_later", null, DateTimeOffset.UtcNow));

        // Then
        Assert.Equal((HttpStatusCode.Accepted, HttpStatusCode.OK), (asked.StatusCode, notified.StatusCode));
        var refund = Assert.Single(await RefundsAsync(server, payment));
        Assert.Equal((RefundState.Succeeded, "re_later"), (refund.State, refund.CompanyReference));
    }

    [FunctionalFact]
    public async Task GivenAViewer_WhenTheyRefund_ThenTheyAreRefusedWith403()
    {
        var server = Server();
        var shop = await SubscribeAsync(server);
        var token = await MemberAsync(server, shop.Seller, MemberRole.Viewer);
        var payment = await PaymentAsync(server, shop);

        var refunded = await SendAsync(server, HttpMethod.Post, Path(shop, payment), token);

        Assert.Equal(HttpStatusCode.Forbidden, refunded.StatusCode);
        Assert.Empty(await RefundsAsync(server, payment));
    }

    [FunctionalFact]
    public async Task GivenAnotherSellersPayment_WhenAnAdminRefundsIt_ThenTheApiAnswers404()
    {
        var server = Server();
        var mine = await SubscribeAsync(server);
        var theirs = await SubscribeAsync(server);
        var token = await MemberAsync(server, mine.Seller, MemberRole.Admin);
        var payment = await PaymentAsync(server, theirs);

        var refunded = await SendAsync(server, HttpMethod.Post,
            $"/api/sellers/{mine.Seller.PublicId}/payments/{payment.PublicId}/refunds", token);

        Assert.Equal(HttpStatusCode.NotFound, refunded.StatusCode);
    }
}
