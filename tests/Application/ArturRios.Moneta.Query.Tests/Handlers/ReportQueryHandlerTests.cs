using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Query.Handlers;
using ArturRios.Moneta.Query.Input;
using ArturRios.Moneta.Shared.Messages;
using ArturRios.Moneta.Shared.Reports;
using ArturRios.Moneta.Shared.Sellers;
using ArturRios.Util.Test.Attributes;
using ArturRios.Util.Test.Mock;
using Microsoft.Extensions.Time.Testing;

namespace ArturRios.Moneta.Query.Tests.Handlers;

/// <summary>UC-43: members see what was charged, refunded and kept, what failed, and what is due (FR-RP-01 to FR-RP-03).</summary>
public class ReportQueryHandlerTests
{
    private static readonly DateTimeOffset s_now = new(2027, 3, 10, 12, 0, 0, TimeSpan.Zero);

    private readonly FakeTimeProvider _clock = new(s_now);
    private readonly AsyncFakeRepository<Member, long> _members = new();
    private readonly AsyncFakeRepository<Subscription, long> _subscriptions = new();
    private readonly AsyncFakeRepository<Bill, long> _bills = new();
    private readonly AsyncFakeRepository<Payment, long> _payments = new();
    private readonly AsyncFakeRepository<Refund, long> _refunds = new();
    private readonly Guid _viewer = Guid.NewGuid();
    private readonly Seller _seller = Seller.Create("Alpha", "BR", s_now.AddYears(-1));
    private readonly Seller _other = Seller.Create("Beta", "BR", s_now.AddYears(-1));
    private long _nextId;

    public ReportQueryHandlerTests() =>
        _members.CreateAsync(Member.Create(_seller, _viewer, "Viewer", "viewer@example.com", MemberRole.Viewer,
            s_now)).GetAwaiter().GetResult();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private SellerAccess Access => new(_members, new AsyncFakeRepository<FormerMember, long>());

    /// <summary>A customer's subscription from <paramref name="at" />, with its first bill, charged and paid then.</summary>
    private async Task<(Subscription Subscription, Bill Bill, Payment Payment)> SubscribeAsync(DateTimeOffset at,
        string country = "BR", Seller? seller = null, bool paid = true)
    {
        seller ??= _seller;
        var customer = Customer.Create(seller, $"c{++_nextId}@example.com", $"Customer {_nextId}", country, null, at);
        customer.Id = _nextId;
        var product = Product.Create(seller, "Pro", null, ProductKind.Plan, _viewer, at);
        var price = Price.Create(product, new PriceTerms(1000, 200, PriceInterval.Monthly, null, false), _viewer, at);
        var checkout = Checkout.Open(Integration.Create(seller, "App", _viewer, at), new CheckoutTerms(price, 1, null,
            null, customer.Email, null, new Dictionary<string, string>(), "https://app.example.com/ok",
            "https://app.example.com/back", at.AddHours(2)), at);
        checkout.SetCustomerDetails(customer.Email!, customer.Name!, country, null);
        var account = PaymentAccount.Connect(seller, "stripe", "creds", 1, new Dictionary<string, string>(),
            [PaymentMethodKind.Card], ["BRL", "USD"], _viewer, at);
        var card = PaymentMethod.Card(customer, account, "pm_1", "cus_1", "visa", "4242", 12, 2030, country, at);
        var bill = Bill.ForCheckout(checkout, customer, at);
        bill.Id = ++_nextId;
        var payment = Payment.Charge(bill, card, 1, at);
        payment.Id = ++_nextId;

        if (paid)
        {
            payment.Succeed("ch_1", at, card);
            bill.MarkPaid(at);
        }
        else
        {
            payment.Fail(PaymentFailureKind.Decline, "declined", "ch_1", at);
        }

        var subscription = Subscription.Start(checkout, customer, card, trial: false, at);
        subscription.Id = ++_nextId;
        bill.BelongTo(subscription);
        await _subscriptions.CreateAsync(subscription, Token);
        await _bills.CreateAsync(bill, Token);
        await _payments.CreateAsync(payment, Token);

        return (subscription, bill, payment);
    }

    private async Task RefundAsync(Payment payment, long amount, DateTimeOffset at)
    {
        var refund = Refund.Start(payment, amount, RefundKind.Seller, "member", at);
        refund.Succeed(at);
        await _refunds.CreateAsync(refund, Token);
    }

    private ChargedReportQueryHandler Charged() => new(Access, _payments, _refunds, _clock);

    private static DateOnly Day(int month, int day) => new(2027, month, day);

    [UnitFact]
    public async Task GivenPaymentsAndRefunds_WhenAMemberSeesTheChargedReportByDay_ThenEachDayAndCurrencyAddsUp()
    {
        // Steps 1 and 2 (FR-RP-01)
        var (_, _, first) = await SubscribeAsync(s_now.AddDays(-3));
        await SubscribeAsync(s_now.AddDays(-3).AddHours(2));
        await SubscribeAsync(s_now.AddDays(-1));
        await SubscribeAsync(s_now.AddDays(-1), "US");
        await RefundAsync(first, 300, s_now.AddDays(-1));
        await SubscribeAsync(s_now.AddDays(-2), paid: false);
        await SubscribeAsync(s_now.AddDays(-40));
        await SubscribeAsync(s_now.AddDays(-1), seller: _other);

        var output = await Charged().HandleAsync(new ChargedReportQuery
        {
            SellerId = _seller.PublicId,
            IdentityId = _viewer,
            From = Day(3, 1),
            To = Day(3, 10)
        }, Token);

        Assert.Equal([ReportMessages.ChargedRetrieved], output.Messages);
        var report = output.Data!.Report;
        Assert.Equal((Day(3, 1), Day(3, 10), ReportGrouping.Day), (report.From, report.To, report.By));
        Assert.Equal(["BRL", "USD"], report.Currencies.Select(x => x.Currency));
        var brl = report.Currencies[0];
        Assert.Equal((3000L, 300L, 2700L), (brl.Charged, brl.Refunded, brl.Kept));
        Assert.Equal([new ChargedRow(Day(3, 7), 2000, 0, 2000), new ChargedRow(Day(3, 9), 1000, 300, 700)], brl.Rows);
        Assert.Equal([new ChargedRow(Day(3, 9), 200, 0, 200)], report.Currencies[1].Rows);
    }

    [UnitFact]
    public async Task GivenPaymentsInTwoMonths_WhenAMemberSeesTheChargedReportByMonth_ThenEachMonthAddsUp()
    {
        await SubscribeAsync(s_now.AddDays(-40));
        await SubscribeAsync(s_now.AddDays(-1));

        var output = await Charged().HandleAsync(new ChargedReportQuery
        {
            SellerId = _seller.PublicId,
            IdentityId = _viewer,
            From = Day(1, 1),
            To = Day(3, 31),
            By = ReportGrouping.Month
        }, Token);

        Assert.Equal([new ChargedRow(Day(1, 1), 1000, 0, 1000), new ChargedRow(Day(3, 1), 1000, 0, 1000)],
            Assert.Single(output.Data!.Report.Currencies).Rows);
    }

    [UnitFact]
    public async Task GivenNoPeriod_WhenAMemberSeesTheChargedReport_ThenTheLast30DaysAreShown()
    {
        var output = await Charged().HandleAsync(new ChargedReportQuery
        {
            SellerId = _seller.PublicId,
            IdentityId = _viewer
        }, Token);

        // AF-03: nothing happened, so the figures are empty, not an error.
        Assert.Equal((Day(2, 9), Day(3, 10)), (output.Data!.Report.From, output.Data.Report.To));
        Assert.Empty(output.Data.Report.Currencies);
    }

    [UnitFact]
    public async Task GivenAPeriodEndingBeforeItStarts_WhenAMemberAsksForAReport_ThenItIsRefused()
    {
        // AF-02
        var query = new ChargedReportQuery
        {
            SellerId = _seller.PublicId,
            IdentityId = _viewer,
            From = Day(3, 10),
            To = Day(3, 1)
        };

        var charged = await Charged().HandleAsync(query, Token);
        var due = await new DueReportQueryHandler(Access, _bills, _subscriptions, _clock).HandleAsync(
            new DueReportQuery { SellerId = _seller.PublicId, IdentityId = _viewer, From = Day(3, 10), To = Day(3, 1) },
            Token);

        Assert.Equal([ReportMessages.PeriodInvalid], charged.Errors);
        Assert.Equal([ReportMessages.PeriodInvalid], due.Errors);
    }

    [UnitFact]
    public async Task GivenSomeoneOutsideTheSeller_WhenTheyAskForAReport_ThenTheSellerIsNotFound()
    {
        // AF-01
        var output = await Charged().HandleAsync(new ChargedReportQuery
        {
            SellerId = _seller.PublicId,
            IdentityId = Guid.NewGuid()
        }, Token);

        Assert.Equal([SellerAccessMessages.NotFound], output.Errors);
    }

    [UnitFact]
    public async Task GivenFailuresAndTroubledSubscriptions_WhenAMemberSeesThem_ThenOnlyTheSellersAreListed()
    {
        // Step 3 (FR-RP-02)
        var (_, _, failed) = await SubscribeAsync(s_now.AddDays(-2), paid: false);
        await SubscribeAsync(s_now.AddDays(-2), paid: false, seller: _other);
        var (pastDue, pastDueBill, _) = await SubscribeAsync(s_now.AddDays(-40));
        pastDue.FallPastDue(pastDueBill);
        var (suspended, suspendedBill, _) = await SubscribeAsync(s_now.AddDays(-50));
        suspended.FallPastDue(suspendedBill);
        suspended.Suspend(s_now.AddDays(-1), 30);
        await SubscribeAsync(s_now.AddDays(-3));

        var output = await new FailuresReportQueryHandler(Access, _payments, _subscriptions, _clock).HandleAsync(
            new FailuresReportQuery { SellerId = _seller.PublicId, IdentityId = _viewer }, Token);

        Assert.Equal([ReportMessages.FailuresRetrieved], output.Messages);
        var report = output.Data!.Report;
        var row = Assert.Single(report.FailedPayments);
        Assert.Equal((failed.PublicId, "BRL", 1000L, PaymentFailureKind.Decline),
            (row.PaymentId, row.Currency, row.Amount, row.FailureKind));
        Assert.Equal([(suspended.PublicId, SubscriptionState.Suspended), (pastDue.PublicId, SubscriptionState.PastDue)],
            report.Subscriptions.Select(x => (x.SubscriptionId, x.State)));
    }

    [UnitFact]
    public async Task GivenOpenBillsAndRenewals_WhenAMemberSeesWhatIsDue_ThenEachCurrencyAddsUpTheirTotals()
    {
        // Step 4 (FR-RP-03)
        var (renewing, _, _) = await SubscribeAsync(s_now.AddDays(-5));
        var (_, open, _) = await SubscribeAsync(s_now.AddDays(3), paid: false);
        var (canceling, _, _) = await SubscribeAsync(s_now.AddDays(-5));
        canceling.SetCancelAtPeriodEnd(true);
        await SubscribeAsync(s_now.AddDays(-5), "US");
        await SubscribeAsync(s_now.AddDays(-5), seller: _other);

        var output = await new DueReportQueryHandler(Access, _bills, _subscriptions, _clock).HandleAsync(
            new DueReportQuery { SellerId = _seller.PublicId, IdentityId = _viewer }, Token);

        Assert.Equal([ReportMessages.DueRetrieved], output.Messages);
        var report = output.Data!.Report;
        Assert.Equal((Day(3, 10), Day(4, 8)), (report.From, report.To));
        Assert.Equal([new DueCurrency("BRL", 1000, 1000, 2000), new DueCurrency("USD", 0, 200, 200)],
            report.Currencies);
        Assert.Equal(open.PublicId, Assert.Single(report.Bills).BillId);
        Assert.Contains(report.Renewals, x => x.SubscriptionId == renewing.PublicId && x.Amount == 1000);
        Assert.DoesNotContain(report.Renewals, x => x.SubscriptionId == canceling.PublicId);
    }
}
