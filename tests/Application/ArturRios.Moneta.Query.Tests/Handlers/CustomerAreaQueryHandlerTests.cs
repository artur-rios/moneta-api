using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Query.Handlers;
using ArturRios.Moneta.Query.Input;
using ArturRios.Moneta.Shared.Messages;
using ArturRios.Util.Test.Attributes;
using ArturRios.Util.Test.Mock;
using Microsoft.Extensions.Time.Testing;

namespace ArturRios.Moneta.Query.Tests.Handlers;

/// <summary>UC-39 steps 1 and 2: a customer session reads its own customer's subscriptions, bills and details.</summary>
public class CustomerAreaQueryHandlerTests
{
    private static readonly DateTimeOffset s_now = new(2027, 3, 10, 12, 0, 0, TimeSpan.Zero);

    private readonly AsyncFakeRepository<Subscription, long> _subscriptions = new();
    private readonly AsyncFakeRepository<Bill, long> _bills = new();
    private readonly AsyncFakeRepository<Payment, long> _payments = new();
    private readonly AsyncFakeRepository<Customer, long> _customers = new();
    private readonly AsyncFakeRepository<Receipt, long> _receipts = new();
    private readonly Guid _person = Guid.NewGuid();
    private readonly Seller _seller = Seller.Create("Alpha", "BR", s_now.AddYears(-1));
    private readonly Integration _integration;
    private readonly Product _pro;
    private readonly Price _monthly;
    private readonly Price _yearly;
    private readonly PaymentAccount _account;
    private readonly Customer _ada;

    public CustomerAreaQueryHandlerTests()
    {
        _integration = Integration.Create(_seller, "App", _person, s_now);
        _pro = Product.Create(_seller, "Pro", null, ProductKind.Plan, _person, s_now);
        _monthly = Price.Create(_pro, new PriceTerms(4990, 990, PriceInterval.Monthly, null, true), _person, s_now);
        _yearly = Price.Create(_pro, new PriceTerms(49900, 9900, PriceInterval.Yearly, null, true), _person, s_now);
        _account = PaymentAccount.Connect(_seller, "fake", "secret", 1, new Dictionary<string, string>(),
            [PaymentMethodKind.Card], ["BRL"], _person, s_now);
        _ada = Customer.Create(_seller, "ada@example.com", "Ada", "BR", null, s_now);
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private PaymentMethod Card(Customer customer, string last4) =>
        PaymentMethod.Card(customer, _account, $"pm_{last4}", "cus_1", "visa", last4, 12, 2030, "BR", s_now);

    /// <summary>A paid subscription of <paramref name="customer" />, its first bill and the payment that paid it.</summary>
    private async Task<(Subscription Subscription, Bill Bill, Payment Payment)> SubscribeAsync(Customer customer,
        int quantity = 2, Coupon? coupon = null, DateTimeOffset? at = null)
    {
        var now = at ?? s_now.AddDays(-5);
        var checkout = Checkout.Open(_integration, new CheckoutTerms(_monthly, quantity, coupon, null,
            customer.Email, null, new Dictionary<string, string>(), "https://app.example.com/ok",
            "https://app.example.com/back", now.AddHours(2)), now);
        checkout.SetCustomerDetails(customer.Email!, customer.Name!, customer.BillingCountry, null);
        var card = Card(customer, "4242");
        var bill = Bill.ForCheckout(checkout, customer, now);
        var payment = Payment.Charge(bill, card, 1, now);
        payment.Succeed("ch_1", now, card);
        bill.MarkPaid(now);
        var subscription = Subscription.Start(checkout, customer, card, trial: false, now);
        bill.BelongTo(subscription);
        await _subscriptions.CreateAsync(subscription, Token);
        await _bills.CreateAsync(bill, Token);
        await _payments.CreateAsync(payment, Token);

        return (subscription, bill, payment);
    }

    [UnitFact]
    public async Task GivenACustomersSubscription_WhenTheyReadThem_ThenItsPlanPriceNextChargeAndMethodsAreShown()
    {
        // Given
        var coupon = Coupon.Create(_seller, new CouponTerms("SAVE10", 10m, null, null, CouponDuration.Forever, null,
            null, null), [], _person, s_now);
        var (subscription, _, _) = await SubscribeAsync(_ada, coupon: coupon);
        subscription.ScheduleChange(_yearly, 3);

        // When (step 1, FR-CA-04)
        var output = await new ListCustomerSubscriptionsQueryHandler(_subscriptions)
            .HandleAsync(new ListCustomerSubscriptionsQuery { CustomerId = _ada.PublicId }, Token);

        // Then
        Assert.True(output.Success, string.Join(", ", output.Errors));
        Assert.Equal([CustomerAreaMessages.SubscriptionsRetrieved], output.Messages);
        var view = Assert.Single(output.Data!.Subscriptions);
        Assert.Equal((subscription.PublicId, SubscriptionState.Active, "Pro", "BRL", 4990L, PriceInterval.Monthly, true, 2),
            (view.Id, view.State, view.ProductName, view.Currency, view.UnitAmount, view.Interval, view.PerSeat,
                view.Quantity));
        Assert.Equal("SAVE10", view.CouponCode);
        Assert.Equal(subscription.CurrentPeriodEnd, view.NextChargeAt);
        Assert.Equal(subscription.NextTotal(), view.NextChargeAmount);
        Assert.Equal(134730L, view.NextChargeAmount);
        Assert.Equal((_yearly.PublicId, 49900L, PriceInterval.Yearly, 3, subscription.CurrentPeriodEnd),
            (view.ScheduledChange!.PriceId, view.ScheduledChange.UnitAmount, view.ScheduledChange.Interval,
                view.ScheduledChange.Quantity, view.ScheduledChange.At));
        Assert.Equal(("visa", "4242", "2030-12"),
            (view.DefaultMethod!.CardBrand, view.DefaultMethod.CardLast4, view.DefaultMethod.CardExpiry));
        Assert.Null(view.BackupMethod);
    }

    [UnitFact]
    public async Task GivenASubscriptionThatWillNotRenew_WhenItIsRead_ThenNoNextChargeIsShown()
    {
        var (subscription, _, _) = await SubscribeAsync(_ada);
        subscription.Cancel(s_now);

        var view = Assert.Single((await new ListCustomerSubscriptionsQueryHandler(_subscriptions)
            .HandleAsync(new ListCustomerSubscriptionsQuery { CustomerId = _ada.PublicId }, Token)).Data!.Subscriptions);

        Assert.Equal(SubscriptionState.Canceled, view.State);
        Assert.Null(view.NextChargeAt);
        Assert.Null(view.NextChargeAmount);
        Assert.Null(view.ScheduledChange);
    }

    [UnitFact]
    public async Task GivenAnotherCustomersRecords_WhenACustomerReadsTheirs_ThenOnlyTheirOwnAreShown()
    {
        // FR-AU-12
        var bob = Customer.Create(_seller, "bob@example.com", "Bob", "BR", null, s_now);
        await SubscribeAsync(bob);
        var (subscription, bill, _) = await SubscribeAsync(_ada);

        var subscriptions = await new ListCustomerSubscriptionsQueryHandler(_subscriptions)
            .HandleAsync(new ListCustomerSubscriptionsQuery { CustomerId = _ada.PublicId }, Token);
        var bills = await new ListCustomerBillsQueryHandler(_bills, _payments, new FakeTimeProvider(s_now))
            .HandleAsync(new ListCustomerBillsQuery { CustomerId = _ada.PublicId }, Token);

        Assert.Equal(subscription.PublicId, Assert.Single(subscriptions.Data!.Subscriptions).Id);
        Assert.Equal(bill.PublicId, Assert.Single(bills.Data!.Bills).Id);
    }

    [UnitFact]
    public async Task GivenACustomersBills_WhenTheyReadThem_ThenTheNewestComesFirstWithItsLinesAndPayments()
    {
        // Given
        var (_, first, payment) = await SubscribeAsync(_ada, at: s_now.AddMonths(-2));
        var (_, second, _) = await SubscribeAsync(_ada, at: s_now.AddDays(-1));

        // When (step 2, FR-CA-05)
        var output = await new ListCustomerBillsQueryHandler(_bills, _payments, new FakeTimeProvider(s_now))
            .HandleAsync(new ListCustomerBillsQuery { CustomerId = _ada.PublicId }, Token);

        // Then
        Assert.Equal([CustomerAreaMessages.BillsRetrieved], output.Messages);
        Assert.Equal([second.PublicId, first.PublicId], output.Data!.Bills.Select(x => x.Id));
        var view = output.Data.Bills[1];
        Assert.Equal((BillState.Paid, "BRL", first.Total, first.PaidAt), (view.State, view.Currency, view.Total,
            view.PaidAt));
        Assert.Equal(first.Lines.Count, view.Lines.Count);
        var paid = Assert.Single(view.Payments);
        Assert.Equal((payment.PublicId, PaymentState.Succeeded, first.Total, "visa", "4242"),
            (paid.Id, paid.State, paid.Amount, paid.CardBrand, paid.CardLast4));
    }

    [UnitFact]
    public async Task GivenPaymentsOfThisWeekAndOlder_WhenTheCustomerReadsTheirBills_ThenEachSaysHowItIsRefunded()
    {
        // Given (UC-33 step 1, AF-01)
        var (_, old, _) = await SubscribeAsync(_ada, at: s_now.AddDays(-8));
        var (_, recent, _) = await SubscribeAsync(_ada, at: s_now.AddDays(-1));

        // When
        var output = await new ListCustomerBillsQueryHandler(_bills, _payments, new FakeTimeProvider(s_now))
            .HandleAsync(new ListCustomerBillsQuery { CustomerId = _ada.PublicId }, Token);

        // Then
        var bills = output.Data!.Bills;
        Assert.Equal(CustomerRefundOption.Automatic,
            Assert.Single(bills.Single(x => x.Id == recent.PublicId).Payments).RefundOption);
        Assert.Equal(CustomerRefundOption.AskSeller,
            Assert.Single(bills.Single(x => x.Id == old.PublicId).Payments).RefundOption);
    }

    [UnitFact]
    public async Task GivenARefundedPayment_WhenTheCustomerReadsTheirBills_ThenItsRefundsAreShownOldestFirst()
    {
        // Given (UC-34, FR-CA-05)
        var (_, _, payment) = await SubscribeAsync(_ada);
        var failed = Refund.Start(payment, 1_000, RefundKind.Seller, "member", s_now);
        failed.Fail(s_now);
        var refunded = Refund.Start(payment, 1_500, RefundKind.Seller, "member", s_now.AddMinutes(1));
        refunded.Succeed(s_now.AddMinutes(2));

        // When
        var output = await new ListCustomerBillsQueryHandler(_bills, _payments, new FakeTimeProvider(s_now))
            .HandleAsync(new ListCustomerBillsQuery { CustomerId = _ada.PublicId }, Token);

        // Then
        var refunds = Assert.Single(Assert.Single(output.Data!.Bills).Payments).Refunds;
        Assert.Equal([(failed.PublicId, 1_000L, RefundState.Failed), (refunded.PublicId, 1_500L, RefundState.Succeeded)],
            refunds.Select(x => (x.Id, x.Amount, x.State)));
        Assert.Equal(s_now.AddMinutes(2), refunds[1].SettledAt);
    }

    [UnitFact]
    public async Task GivenAPaidBillWithItsReceipt_WhenTheCustomerReadsTheirBills_ThenTheReceiptIsNamed()
    {
        // Given (UC-36 step 2)
        var (_, bill, payment) = await SubscribeAsync(_ada);
        var receipt = Receipt.Issue(bill, payment, s_now);

        // When
        var view = Assert.Single((await new ListCustomerBillsQueryHandler(_bills, _payments, new FakeTimeProvider(s_now))
            .HandleAsync(new ListCustomerBillsQuery { CustomerId = _ada.PublicId }, Token)).Data!.Bills);

        // Then
        Assert.Equal((receipt.PublicId, 1L), (view.ReceiptId, view.ReceiptNumber));
    }

    [UnitFact]
    public async Task GivenTheirReceipt_WhenTheCustomerReadsIt_ThenItsNumberAndContentAreShown()
    {
        // Given (FR-CA-05)
        var (_, bill, payment) = await SubscribeAsync(_ada);
        var receipt = Receipt.Issue(bill, payment, s_now);
        await _receipts.CreateAsync(receipt, Token);

        // When
        var output = await new GetCustomerReceiptQueryHandler(_receipts)
            .HandleAsync(new GetCustomerReceiptQuery { CustomerId = _ada.PublicId, ReceiptId = receipt.PublicId },
                Token);

        // Then
        Assert.Equal([CustomerAreaMessages.ReceiptRetrieved], output.Messages);
        var view = output.Data!.Receipt;
        Assert.Equal((receipt.PublicId, 1L, s_now, "Alpha", bill.Total), (view.Id, view.Number, view.IssuedAt,
            view.Content.Seller.Name, view.Content.Bill.Total));
    }

    [UnitFact]
    public async Task GivenAnotherCustomersReceipt_WhenACustomerReadsIt_ThenItIsNotFound()
    {
        // FR-AU-12
        var bob = Customer.Create(_seller, "bob@example.com", "Bob", "BR", null, s_now);
        var (_, bill, payment) = await SubscribeAsync(bob);
        var receipt = Receipt.Issue(bill, payment, s_now);
        await _receipts.CreateAsync(receipt, Token);

        var output = await new GetCustomerReceiptQueryHandler(_receipts)
            .HandleAsync(new GetCustomerReceiptQuery { CustomerId = _ada.PublicId, ReceiptId = receipt.PublicId },
                Token);

        Assert.Equal([CustomerAreaMessages.ReceiptNotFound], output.Errors);
    }

    [UnitFact]
    public async Task GivenACustomer_WhenTheyReadTheirDetails_ThenTheirNameCountryAndTaxNumberAreShown()
    {
        await _customers.CreateAsync(_ada, Token);

        var output = await new GetCustomerDetailsQueryHandler(_customers)
            .HandleAsync(new GetCustomerDetailsQuery { CustomerId = _ada.PublicId }, Token);

        Assert.Equal([CustomerAreaMessages.DetailsRetrieved], output.Messages);
        Assert.Equal(("Ada", "ada@example.com", "BR", (string?)null),
            (output.Data!.Details!.Name, output.Data.Details.Email, output.Data.Details.BillingCountry,
                output.Data.Details.TaxNumber));
    }

    [UnitFact]
    public async Task GivenNoSuchCustomer_WhenTheirDetailsAreRead_ThenTheyAreNotFound()
    {
        var output = await new GetCustomerDetailsQueryHandler(_customers)
            .HandleAsync(new GetCustomerDetailsQuery { CustomerId = Guid.NewGuid() }, Token);

        Assert.Equal([CustomerAreaMessages.CustomerNotFound], output.Errors);
    }
}
