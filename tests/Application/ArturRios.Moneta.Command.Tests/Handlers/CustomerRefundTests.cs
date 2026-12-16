using ArturRios.Billing.Gateway;
using ArturRios.Billing.Testing;
using ArturRios.Moneta.Command.Handlers;
using ArturRios.Moneta.Command.Input;
using ArturRios.Moneta.Command.Output;
using ArturRios.Moneta.Command.Tests.Support;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Shared.Messages;
using ArturRios.Output;
using ArturRios.Util.Test.Attributes;
using ArturRios.Util.Test.Mock;
using Microsoft.Extensions.Time.Testing;

namespace ArturRios.Moneta.Command.Tests.Handlers;

/// <summary>
///     UC-33: within 7 days of a payment, the customer gets it back in full, automatically, and a subscription it paid
///     for is canceled at once (FR-RF-01 – FR-RF-04, FR-RF-08, FR-EM-09).
/// </summary>
public class CustomerRefundTests
{
    private static readonly DateTimeOffset s_paid = new(2027, 3, 1, 12, 0, 0, TimeSpan.Zero);

    private readonly FakeTimeProvider _clock = new(s_paid.AddDays(3));
    private readonly AsyncFakeRepository<Payment, long> _payments = new();
    private readonly AsyncFakeRepository<Refund, long> _refunds = new();
    private readonly AsyncFakeRepository<Subscription, long> _subscriptions = new();
    private readonly AsyncFakeRepository<Bill, long> _bills = new();
    private readonly AsyncFakeRepository<OutgoingEmail, long> _emails = new();
    private readonly RecordingOutbox _outbox = new();
    private readonly RecordingEvents _events = new();
    private readonly AccountGateways _gateways = new();
    private readonly Guid _person = Guid.NewGuid();
    private readonly Seller _seller;
    private readonly PaymentAccount _account;
    private readonly Customer _customer;
    private long _nextId;

    public CustomerRefundTests()
    {
        _seller = Seller.Create("Alpha", "BR", s_paid.AddYears(-1));
        _account = PaymentAccount.Connect(_seller, "stripe", "creds", 1, new Dictionary<string, string>(),
            [PaymentMethodKind.Card], ["BRL"], _person, s_paid);
        _account.Id = 1;
        _customer = Customer.Create(_seller, "ada@example.com", "Ada", "BR", null, s_paid);
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private FakePaymentGateway Company => _gateways.For(_account);

    private Refunds Refunds() => new(_payments, _refunds, _emails, _outbox, _gateways, _events,
        new TestTransactions(), _clock);

    private SubscriptionChanges Changes() => new(_subscriptions, _bills, _payments,
        new AsyncFakeRepository<Price, long>(), new AsyncFakeRepository<Coupon, long>(), _gateways, _events,
        new TestTransactions(), _clock);

    private Renewals Renewals() => new(_subscriptions, _bills, _payments, _emails, _gateways, _events, _outbox,
        new TestLinks(), new TestTransactions(), _clock, Changes());

    private RequestCustomerRefundCommandHandler Handler() => new(Refunds(), Changes(), Renewals(), _payments, _clock);

    /// <summary>A card payment of the customer's, made at <see cref="s_paid" />; with a plan, its subscription's first.</summary>
    private Payment Paid(bool plan = false, Customer? customer = null)
    {
        var owner = customer ?? _customer;
        var product = Product.Create(_seller, "Pro", null, plan ? ProductKind.Plan : ProductKind.OneOff, _person,
            s_paid);
        var price = Price.Create(product,
            new PriceTerms(5_000, null, plan ? PriceInterval.Monthly : null, null, false), _person, s_paid);
        var checkout = Checkout.Open(Integration.Create(_seller, "App", _person, s_paid), new CheckoutTerms(price, 1,
            null, null, "ada@example.com", null, new Dictionary<string, string>(), "https://app.example.com/ok",
            "https://app.example.com/back", s_paid.AddHours(2)), s_paid);
        checkout.SetCustomerDetails("ada@example.com", "Ada", "BR", null);
        var bill = Bill.ForCheckout(checkout, owner, s_paid);

        if (plan)
        {
            var method = PaymentMethod.Card(owner, _account, "pm_1", "cus_1", "visa", "4242", 12, 2030, "BR", s_paid);
            var subscription = Subscription.Start(checkout, owner, method, false, s_paid);
            subscription.UseMethods(method, null);
            subscription.Id = ++_nextId;
            bill.BelongTo(subscription);
            _subscriptions.CreateAsync(subscription).GetAwaiter().GetResult();
        }

        _bills.CreateAsync(bill).GetAwaiter().GetResult();
        var payment = Payment.Start(bill, _account, Guid.NewGuid(), s_paid);
        payment.Id = ++_nextId;
        payment.Succeed($"pi_{_nextId}", s_paid);
        _payments.CreateAsync(payment).GetAwaiter().GetResult();

        return payment;
    }

    private Task<DataOutput<RefundCommandOutput?>> AskAsync(Payment payment, Customer? customer = null) =>
        Handler().HandleAsync(new RequestCustomerRefundCommand
        {
            CustomerId = (customer ?? _customer).PublicId,
            PaymentId = payment.PublicId
        }, Ct);

    private List<RefundRequest> RefundCalls => [.. Company.Calls.Where(x => x.Operation == GatewayOperations.Refund)
        .Select(x => (RefundRequest)x.Request!)];

    [UnitFact]
    public async Task GivenACardPaymentOf3DaysAgo_WhenTheCustomerAsks_ThenItIsRefundedInFullAndTheyAreEmailed()
    {
        // Arrange
        var payment = Paid();

        // Act
        var output = await AskAsync(payment);

        // Assert
        Assert.Equal([RefundMessages.Succeeded], output.Messages);
        var refund = Assert.Single(_refunds.Query());
        Assert.Equal((5_000L, RefundKind.Automatic, Refund.ByCustomer, RefundState.Succeeded),
            (refund.Amount, refund.Kind, refund.RequestedBy, refund.State));
        Assert.Equal(5_000, Assert.Single(RefundCalls).Amount.Amount);
        Assert.Equal([EventTypes.RefundSucceeded], _events.Types);
        Assert.Equal("ada@example.com", Assert.Single(_outbox.Queued).To);
    }

    [UnitFact]
    public async Task GivenASubscriptionsPayment_WhenTheCustomerHasItRefunded_ThenTheSubscriptionIsCanceledAtOnce()
    {
        // Arrange
        var payment = Paid(plan: true);

        // Act
        var output = await AskAsync(payment);

        // Assert
        Assert.True(output.Success);
        var subscription = Assert.Single(_subscriptions.Query());
        Assert.Equal((SubscriptionState.Canceled, _clock.GetUtcNow()), (subscription.State, subscription.CanceledAt));
        Assert.Equal([EventTypes.RefundSucceeded, EventTypes.SubscriptionCanceled], _events.Types);
    }

    [UnitFact]
    public async Task GivenTheCompanyAnswersPending_WhenTheCustomerAsks_ThenTheRefundWaitsAndTheSubscriptionEnds()
    {
        // Arrange
        var payment = Paid(plan: true);
        Company.Script(GatewayOperations.Refund, GatewayResult<GatewayRefund>.Succeeded(new GatewayRefund
        {
            RefundId = "re_1",
            PaymentId = payment.CompanyReference!,
            Amount = new Money(5_000, "BRL"),
            State = GatewayRefundStates.Pending
        }));

        // Act
        var output = await AskAsync(payment);

        // Assert
        Assert.Equal([RefundMessages.Processing], output.Messages);
        Assert.Equal(RefundState.Pending, Assert.Single(_refunds.Query()).State);
        Assert.Equal(SubscriptionState.Canceled, Assert.Single(_subscriptions.Query()).State);
    }

    [UnitFact]
    public async Task GivenTheCompanyRefusesIt_WhenTheCustomerAsks_ThenTheSubscriptionIsKept()
    {
        // Arrange
        var payment = Paid(plan: true);
        Company.Script(GatewayOperations.Refund, GatewayResult<GatewayRefund>.Declined("refund_refused", "No."));

        // Act
        var output = await AskAsync(payment);

        // Assert
        Assert.Equal([RefundMessages.Declined], output.Errors);
        Assert.Equal(SubscriptionState.Active, Assert.Single(_subscriptions.Query()).State);
    }

    [UnitFact]
    public async Task GivenAPayment7DaysOld_WhenTheCustomerAsks_ThenTheyAreToldToAskTheSeller()
    {
        // AF-01
        var payment = Paid();
        _clock.SetUtcNow(s_paid.AddDays(7));

        // Act
        var output = await AskAsync(payment);

        // Assert
        Assert.Equal([CustomerRefundMessages.AskSeller], output.Errors);
        Assert.Empty(RefundCalls);
    }

    [UnitFact]
    public async Task GivenAnOpenDispute_WhenTheCustomerAsks_ThenTheRefundIsRefused()
    {
        // AF-02
        var payment = Paid();
        Dispute.Open(payment, "du_1", s_paid.AddDays(1));

        // Act
        var output = await AskAsync(payment);

        // Assert
        Assert.Equal([CustomerRefundMessages.Disputed], output.Errors);
        Assert.Empty(RefundCalls);
    }

    [UnitFact]
    public async Task GivenARefundedPayment_WhenTheCustomerAsksAgain_ThenItIsRefused()
    {
        // AF-03
        var payment = Paid();
        await AskAsync(payment);

        // Act
        var output = await AskAsync(payment);

        // Assert
        Assert.Equal([CustomerRefundMessages.AlreadyRefunded], output.Errors);
        Assert.Single(RefundCalls);
    }

    [UnitFact]
    public async Task GivenAnotherCustomersPayment_WhenTheCustomerAsks_ThenItIsNotFound()
    {
        // AF-06
        var other = Customer.Create(_seller, "bob@example.com", "Bob", "BR", null, s_paid);
        var payment = Paid(customer: other);

        // Act
        var output = await AskAsync(payment);

        // Assert
        Assert.Equal([CustomerRefundMessages.PaymentNotFound], output.Errors);
        Assert.Empty(RefundCalls);
    }

    [UnitFact]
    public async Task GivenARenewalBeingConfirmed_WhenTheCustomerAsks_ThenNothingIsRefundedYet()
    {
        // The subscription could not be ended now (FR-GW-16): the refund waits with it.
        var payment = Paid(plan: true);
        var subscription = Assert.Single(_subscriptions.Query());
        var higher = Price.Create(subscription.Price.Product,
            new PriceTerms(9_000, null, PriceInterval.Monthly, null, false), _person, s_paid);
        var renewal = Bill.ForChange(subscription, subscription.PlanChange(higher, 1, _clock.GetUtcNow()),
            _clock.GetUtcNow());
        await _bills.CreateAsync(renewal, Ct);
        await _payments.CreateAsync(Payment.Charge(renewal, subscription.DefaultMethod!, 1, _clock.GetUtcNow()), Ct);

        // Act
        var output = await AskAsync(payment);

        // Assert
        Assert.Equal([SubscriptionChangeMessages.PaymentSettling], output.Errors);
        Assert.Empty(RefundCalls);
        Assert.Equal(SubscriptionState.Active, subscription.State);
    }
}
