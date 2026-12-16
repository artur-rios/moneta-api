using System.Net;
using ArturRios.Moneta.Data.Configuration;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Shared.Scheduling;
using ArturRios.Moneta.WebApi.Tests.Support;
using ArturRios.Util.Test.Attributes;
using ArturRios.Util.Test.Functional;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ArturRios.Moneta.WebApi.Tests.Controllers;

/// <summary>
///     UC-42 against PostgreSQL: the scheduler deletes the fiscal records and change history past each seller's
///     retention, counted from the end of the year they were made, and the customers left with nothing (FR-CU-09,
///     FR-CU-10).
/// </summary>
public class RetentionTests(FunctionalFixture fixture) : SubscriptionShopTest(fixture)
{
    private static readonly DateTimeOffset s_old = new(2019, 6, 1, 12, 0, 0, TimeSpan.Zero);

    private static async Task RunJobAsync(WebApiHost<Program> server, string name = "delete-expired-records")
    {
        await using var scope = server.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetServices<IScheduledJob>().Single(x => x.Name == name).RunAsync(Token);
    }

    /// <summary>The shop's first bill, paid, with a partial refund and a receipt, all made in 2019.</summary>
    private async Task<(Bill Bill, Payment Payment)> AgeFirstBillAsync(WebApiHost<Program> server, Shop shop,
        bool agePayment = true)
    {
        var token = await MemberAsync(server, shop.Seller, MemberRole.Owner);
        var payment = await QueryDatabaseAsync(server, context => context.Payments.AsNoTracking()
            .SingleAsync(x => x.Bill.CustomerId == shop.Subscription.CustomerId, Token));
        var refunded = await SendAsync(server, HttpMethod.Post,
            $"/api/sellers/{shop.Seller.PublicId}/payments/{payment.PublicId}/refunds", token, new { amount = 100 });
        Assert.Equal(HttpStatusCode.Created, refunded.StatusCode);
        // The receipts job issues the oldest paid bills' first, 50 a run: other tests' bills may come before this one.
        for (var run = 0; run < 40 && !await QueryDatabaseAsync(server, context =>
                 context.Receipts.AnyAsync(x => x.BillId == payment.BillId, Token)); run++)
        {
            await RunJobAsync(server, "issue-receipts");
        }

        await QueryDatabaseAsync(server, async context =>
        {
            var billId = payment.BillId;
            await context.Bills.Where(x => x.Id == billId).ExecuteUpdateAsync(x => x.SetProperty(b => b.DueAt, s_old),
                Token);
            await context.Receipts.Where(x => x.BillId == billId)
                .ExecuteUpdateAsync(x => x.SetProperty(r => r.IssuedAt, s_old), Token);

            if (agePayment)
            {
                await context.Payments.Where(x => x.BillId == billId)
                    .ExecuteUpdateAsync(x => x.SetProperty(p => p.CreatedAt, s_old), Token);
                await context.Refunds.Where(x => x.Payment.BillId == billId)
                    .ExecuteUpdateAsync(x => x.SetProperty(r => r.CreatedAt, s_old), Token);
            }

            return 0;
        });

        var bill = await QueryDatabaseAsync(server, context => context.Bills.AsNoTracking()
            .SingleAsync(x => x.Id == payment.BillId, Token));

        return (bill, payment);
    }

    private static Task<int> CountAsync(WebApiHost<Program> server, long billId) =>
        QueryDatabaseAsync(server, async context =>
            await context.Bills.CountAsync(x => x.Id == billId, Token) +
            await context.Payments.CountAsync(x => x.BillId == billId, Token) +
            await context.Refunds.CountAsync(x => x.Payment.BillId == billId, Token) +
            await context.Receipts.CountAsync(x => x.BillId == billId, Token) +
            await context.Checkouts.CountAsync(x => x.BillId == billId, Token));

    [FunctionalFact]
    public async Task GivenABillAndItsRecordsFromBeforeTheRetention_WhenTheJobRuns_ThenTheyAreDeletedAndTheRestKept()
    {
        // Given
        var server = Server();
        var shop = await SubscribeAsync(server);
        var other = await SubscribeAsync(server);
        var (bill, _) = await AgeFirstBillAsync(server, shop);
        var otherBill = await QueryDatabaseAsync(server, context => context.Bills.AsNoTracking()
            .SingleAsync(x => x.CustomerId == other.Subscription.CustomerId, Token));
        Assert.Equal(5, await CountAsync(server, bill.Id));
        var otherBefore = await CountAsync(server, otherBill.Id);
        await QueryDatabaseAsync(server, async context =>
        {
            var seller = await context.Sellers.SingleAsync(x => x.Id == shop.Seller.Id, Token);
            context.ChangeEntries.AddRange(
                new ChangeEntry { Seller = seller, RecordKind = ChangeRecordKind.Price, At = s_old },
                new ChangeEntry { Seller = seller, RecordKind = ChangeRecordKind.Price, At = DateTimeOffset.UtcNow });

            return await context.SaveChangesAsync(Token);
        });

        // When (steps 1 and 2)
        await RunJobAsync(server);

        // Then
        Assert.Equal(0, await CountAsync(server, bill.Id));
        Assert.Equal(otherBefore, await CountAsync(server, otherBill.Id));
        var (entries, customerKept) = await QueryDatabaseAsync(server, async context => (
            await context.ChangeEntries.Where(x => x.SellerId == shop.Seller.Id).Select(x => x.At).ToListAsync(Token),
            await context.Customers.AnyAsync(x => x.Id == shop.Subscription.CustomerId, Token)));
        Assert.DoesNotContain(entries, x => x < new DateTimeOffset(2020, 1, 1, 0, 0, 0, TimeSpan.Zero));
        Assert.NotEmpty(entries);
        Assert.True(customerKept);
    }

    [FunctionalFact]
    public async Task GivenALongerRetention_WhenTheJobRuns_ThenTheOldBillIsKept()
    {
        // AF-01
        var server = Server();
        var shop = await SubscribeAsync(server);
        var (bill, _) = await AgeFirstBillAsync(server, shop);
        await QueryDatabaseAsync(server, context => context.Sellers.Where(x => x.Id == shop.Seller.Id)
            .ExecuteUpdateAsync(x => x.SetProperty(s => s.RetentionYears, 10), Token));

        await RunJobAsync(server);

        Assert.Equal(5, await CountAsync(server, bill.Id));
    }

    [FunctionalFact]
    public async Task GivenAnOldBillWithARecentPayment_WhenTheJobRuns_ThenTheBillWaitsForItsLatestRecord()
    {
        // Each record keeps its own retention: the bill goes with the last of its payments, refunds and receipt.
        var server = Server();
        var shop = await SubscribeAsync(server);
        var (bill, _) = await AgeFirstBillAsync(server, shop, agePayment: false);

        await RunJobAsync(server);

        Assert.Equal(5, await CountAsync(server, bill.Id));
    }

    /// <summary>A dispute of the payment, opened at <paramref name="openedAt" />.</summary>
    private static Task<int> DisputeAsync(WebApiHost<Program> server, Payment payment, DateTimeOffset openedAt) =>
        QueryDatabaseAsync(server, async context =>
        {
            var tracked = await context.Payments.Include(x => x.PaymentAccount)
                .SingleAsync(x => x.Id == payment.Id, Token);
            context.Disputes.Add(Dispute.Open(tracked, "du_old", openedAt));

            return await context.SaveChangesAsync(Token);
        });

    [FunctionalFact]
    public async Task GivenAnOldBillWithAnOldDispute_WhenTheJobRuns_ThenTheDisputeIsDeletedWithIt()
    {
        // UC-35's disputes keep their payment's retention.
        var server = Server();
        var shop = await SubscribeAsync(server);
        var (bill, payment) = await AgeFirstBillAsync(server, shop);
        await DisputeAsync(server, payment, s_old);

        await RunJobAsync(server);

        Assert.Equal(0, await CountAsync(server, bill.Id));
        Assert.False(await QueryDatabaseAsync(server, context =>
            context.Disputes.AnyAsync(x => x.PaymentId == payment.Id, Token)));
    }

    [FunctionalFact]
    public async Task GivenAnOldBillWithARecentDispute_WhenTheJobRuns_ThenTheBillWaitsForIt()
    {
        var server = Server();
        var shop = await SubscribeAsync(server);
        var (bill, payment) = await AgeFirstBillAsync(server, shop);
        await DisputeAsync(server, payment, DateTimeOffset.UtcNow);

        await RunJobAsync(server);

        Assert.Equal(5, await CountAsync(server, bill.Id));
    }

    [FunctionalFact]
    public async Task GivenOldCustomers_WhenTheJobRuns_ThenOnlyThoseLeftWithNothingAreDeleted()
    {
        // Step 3 and AF-02 (FR-CU-10)
        var server = Server();
        var shop = await SubscribeAsync(server);
        var (empty, withCard) = await QueryDatabaseAsync(server, async context =>
        {
            var seller = await context.Sellers.SingleAsync(x => x.Id == shop.Seller.Id, Token);
            var account = await context.PaymentAccounts.FirstAsync(x => x.SellerId == seller.Id, Token);
            var nothing = Customer.Create(seller, $"old.{Guid.NewGuid():N}@example.com", "Old", "BR", null, s_old);
            var carded = Customer.Create(seller, $"card.{Guid.NewGuid():N}@example.com", "Card", "BR", null, s_old);
            context.Customers.AddRange(nothing, carded);
            context.SessionLinks.Add(SessionLink.Create(nothing, null, TimeSpan.FromMinutes(15), s_old).Link);
            context.PaymentMethods.Add(PaymentMethod.Card(carded, account, $"pm_{Guid.NewGuid():N}", "cus_1", "visa",
                "4242", 12, 2030, "BR", s_old));
            await context.SaveChangesAsync(Token);

            return (nothing.Id, carded.Id);
        });

        await RunJobAsync(server);

        var left = await QueryDatabaseAsync(server, context => context.Customers
            .Where(x => x.Id == empty || x.Id == withCard || x.Id == shop.Subscription.CustomerId).Select(x => x.Id)
            .ToListAsync(Token));
        Assert.Equal([shop.Subscription.CustomerId, withCard], left.Order());
    }

    [FunctionalFact]
    public async Task GivenTwoSchedulerInstances_WhenBothRunAtOnce_ThenEachRecordIsDeletedOnce()
    {
        // AF-03
        var server = Server();
        var shop = await SubscribeAsync(server);
        var (bill, _) = await AgeFirstBillAsync(server, shop);

        await Task.WhenAll(RunJobAsync(server), RunJobAsync(server));

        Assert.Equal(0, await CountAsync(server, bill.Id));
    }
}
