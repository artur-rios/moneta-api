using System.Net;
using ArturRios.Billing.Gateway;
using ArturRios.Billing.Testing;
using ArturRios.Moneta.Command.Handlers;
using ArturRios.Moneta.Command.Output;
using ArturRios.Moneta.Data.Configuration;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Shared.Messages;
using ArturRios.Moneta.WebApi.Tests.Support;
using ArturRios.Output;
using ArturRios.Util.Test.Attributes;
using ArturRios.Util.Test.Functional;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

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
    public async Task GivenTheCompanyFailsBeforeTakingTheRefund_WhenAnAdminRefunds_ThenNoRefundIsKeptAndTheyMayTryAgain()
    {
        // Given
        var server = Server();
        var shop = await SubscribeAsync(server);
        var token = await MemberAsync(server, shop.Seller, MemberRole.Admin);
        var payment = await PaymentAsync(server, shop);
        Company.Script(GatewayOperations.Refund,
            GatewayResult<GatewayRefund>.Unavailable("down", outcomeUnknown: false));

        // When (AF-03)
        var refused = await SendAsync(server, HttpMethod.Post, Path(shop, payment), token, new { amount = 400 });
        var dropped = await RefundsAsync(server, payment);
        var again = await SendAsync(server, HttpMethod.Post, Path(shop, payment), token, new { amount = 400 });

        // Then
        Assert.Equal(HttpStatusCode.ServiceUnavailable, refused.StatusCode);
        Assert.Empty(dropped);
        Assert.Equal(HttpStatusCode.Created, again.StatusCode);
        var refund = Assert.Single(await RefundsAsync(server, payment));
        Assert.Equal((400L, RefundState.Succeeded), (refund.Amount, refund.State));
    }

    [FunctionalFact]
    public async Task GivenTheCompanyTakesNeitherRefund_WhenOneUnitOfWorkRefundsTwoPayments_ThenNoRefundIsKept()
    {
        // Given
        var server = Server();
        var first = await SubscribeAsync(server);
        var second = await SubscribeAsync(server);
        Company.Script(GatewayOperations.Refund,
            GatewayResult<GatewayRefund>.Unavailable("down", outcomeUnknown: false));
        Company.Script(GatewayOperations.Refund,
            GatewayResult<GatewayRefund>.Unavailable("down", outcomeUnknown: false));
        var outputs = new List<DataOutput<RefundCommandOutput?>>();

        // When: as the settle-refunds job refunds what is owed, one payment after another on one context (FR-CK-30).
        await using (var scope = server.Services.CreateAsyncScope())
        {
            var refunds = scope.ServiceProvider.GetRequiredService<Refunds>();

            foreach (var shop in new[] { first, second })
            {
                var payment = await refunds.SellerPaymentAsync(shop.Seller.PublicId,
                    (await PaymentAsync(server, shop)).PublicId, Token);
                outputs.Add(await refunds.RefundAsync(payment!, null, RefundKind.Automatic, Refund.ByApi, null,
                    Token));
            }
        }

        // Then (AF-03)
        Assert.All(outputs, x => Assert.Equal([RefundMessages.CompanyUnavailable], x.Errors));
        Assert.Empty(await RefundsAsync(server, await PaymentAsync(server, first)));
        Assert.Empty(await RefundsAsync(server, await PaymentAsync(server, second)));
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
