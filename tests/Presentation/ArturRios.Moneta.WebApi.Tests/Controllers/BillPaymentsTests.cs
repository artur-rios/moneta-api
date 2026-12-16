using System.Net;
using ArturRios.Moneta.Data.Configuration;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.WebApi.Tests.Support;
using ArturRios.Util.Test.Attributes;
using ArturRios.Util.Test.Functional;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ArturRios.Moneta.WebApi.Tests.Controllers;

/// <summary>
///     UC-30 against PostgreSQL: a subscription bought at a real checkout falls past due, and its customer pays the bill
///     on its page or with their saved card.
/// </summary>
public class BillPaymentsTests(FunctionalFixture fixture) : SubscriptionShopTest(fixture)
{
    /// <summary>The subscription's renewal failed: it is PastDue, and its bill Open.</summary>
    private static async Task<Bill> FallPastDueAsync(WebApiHost<Program> server, Subscription bought)
    {
        await using var scope = server.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var subscription = await context.Subscriptions.Include(x => x.Price).ThenInclude(x => x.Product).Include(x => x.Seller)
            .Include(x => x.Customer).SingleAsync(x => x.Id == bought.Id, Token);
        var bill = Bill.ForRenewal(subscription, new CheckoutTotals(1000, 1000, 0, 1000), null,
            subscription.CurrentPeriodEnd, subscription.CurrentPeriodEnd.AddMonths(1));
        bill.BelongTo(subscription);
        subscription.FallPastDue(bill);
        bill.Failed(DateTimeOffset.UtcNow);
        context.Bills.Add(bill);
        await context.SaveChangesAsync(Token);

        return bill;
    }

    [FunctionalFact]
    public async Task GivenThePayLink_WhenAnyoneHoldingItPaysByCard_ThenTheBillIsPaidAndTheSubscriptionActive()
    {
        // Given
        var server = Server();
        var shop = await SubscribeAsync(server);
        var bill = await FallPastDueAsync(server, shop.Subscription);
        var path = $"/api/bills/{bill.PublicId}";

        // When (steps 1 to 4, without signing in)
        var page = await SendAsync(server, HttpMethod.Get, path, null);
        var entry = await SendAsync(server, HttpMethod.Post, $"{path}/card-entry", null);
        var paid = await SendAsync(server, HttpMethod.Post, $"{path}/payments", null, new { entryToken = "tok_visa" });
        var after = await SendAsync(server, HttpMethod.Get, path, null);
        var again = await SendAsync(server, HttpMethod.Post, $"{path}/card-entry", null);

        // Then (steps 5 and 6, AF-01)
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        var shown = (await BodyAsync(page)).GetProperty("data").GetProperty("bill");
        Assert.True(shown.GetProperty("payable").GetBoolean());
        Assert.Equal(1000, shown.GetProperty("total").GetInt64());
        Assert.Equal("Pro", shown.GetProperty("productName").GetString());
        Assert.False(shown.TryGetProperty("customerId", out _));
        Assert.Equal(HttpStatusCode.OK, entry.StatusCode);
        Assert.Equal(HttpStatusCode.OK, paid.StatusCode);
        Assert.Equal("Paid", (await BodyAsync(after)).GetProperty("data").GetProperty("bill").GetProperty("state")
            .GetString());
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
        Assert.Equal(SubscriptionState.Active, (await ReadAsync(server, shop.Subscription)).State);
        var payment = await QueryDatabaseAsync(server, (AppDbContext context) => context.Payments.AsNoTracking()
            .SingleAsync(x => x.BillId == bill.Id, Token));
        Assert.Equal((PaymentState.Succeeded, 0), (payment.State, payment.Attempt));
    }

    [FunctionalFact]
    public async Task GivenACustomerSession_WhenItPaysWithItsSavedCard_ThenTheBillIsPaid()
    {
        var server = Server();
        var shop = await SubscribeAsync(server);
        var bill = await FallPastDueAsync(server, shop.Subscription);
        var session = await SignInAsync(server, shop.Subscription.CustomerId);
        var card = await QueryDatabaseAsync(server, (AppDbContext context) => context.PaymentMethods.AsNoTracking()
            .SingleAsync(x => x.CustomerId == shop.Subscription.CustomerId, Token));

        var listed = await SendAsync(server, HttpMethod.Get, "/api/customer-area/bills", session);
        var paid = await SendAsync(server, HttpMethod.Post, $"/api/customer-area/bills/{bill.PublicId}/payments",
            session, new { methodId = card.PublicId });

        var overdue = (await BodyAsync(listed)).GetProperty("data").EnumerateArray()
            .Single(x => x.GetProperty("id").GetGuid() == bill.PublicId);
        Assert.True(overdue.GetProperty("payable").GetBoolean());
        Assert.Equal(HttpStatusCode.OK, paid.StatusCode);
        Assert.Equal(SubscriptionState.Active, (await ReadAsync(server, shop.Subscription)).State);
    }

    [FunctionalFact]
    public async Task GivenAnotherCustomersBill_WhenACustomerSessionPaysIt_ThenItIsAsIfItDidNotExist()
    {
        var server = Server();
        var mine = await SubscribeAsync(server);
        var theirs = await SubscribeAsync(server);
        var bill = await FallPastDueAsync(server, theirs.Subscription);
        var session = await SignInAsync(server, mine.Subscription.CustomerId);
        var card = await QueryDatabaseAsync(server, (AppDbContext context) => context.PaymentMethods.AsNoTracking()
            .SingleAsync(x => x.CustomerId == mine.Subscription.CustomerId, Token));

        var paid = await SendAsync(server, HttpMethod.Post, $"/api/customer-area/bills/{bill.PublicId}/payments",
            session, new { methodId = card.PublicId });

        Assert.Equal(HttpStatusCode.NotFound, paid.StatusCode);
        Assert.Equal(SubscriptionState.PastDue, (await ReadAsync(server, theirs.Subscription)).State);
    }

    [FunctionalFact]
    public async Task GivenALinkNoBillHas_WhenItIsOpened_ThenItIsNotFound()
    {
        var server = Server();

        var page = await SendAsync(server, HttpMethod.Get, $"/api/bills/{Guid.NewGuid()}", null);

        Assert.Equal(HttpStatusCode.NotFound, page.StatusCode);
    }
}
