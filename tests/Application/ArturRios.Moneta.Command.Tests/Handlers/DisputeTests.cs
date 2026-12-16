using ArturRios.Billing.Gateway;
using ArturRios.Moneta.Command.Handlers;
using ArturRios.Moneta.Command.Tests.Support;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Shared.Payments;
using ArturRios.Util.Test.Attributes;
using ArturRios.Util.Test.Mock;
using Microsoft.Extensions.Time.Testing;

namespace ArturRios.Moneta.Command.Tests.Handlers;

/// <summary>
///     UC-35: a dispute a company reports on a payment is recorded, its seller's Owners and Admins emailed and its apps
///     told; its outcome closes it, and a lost one suspends the subscription it paid (FR-RF-09 – FR-RF-12).
/// </summary>
public class DisputeTests
{
    private static readonly DateTimeOffset s_start = new(2027, 3, 1, 12, 0, 0, TimeSpan.Zero);

    private readonly FakeTimeProvider _clock = new(s_start.AddDays(10));
    private readonly AsyncFakeRepository<Payment, long> _payments = new();
    private readonly AsyncFakeRepository<Dispute, long> _disputes = new();
    private readonly AsyncFakeRepository<Subscription, long> _subscriptions = new();
    private readonly AsyncFakeRepository<Member, long> _members = new();
    private readonly AsyncFakeRepository<OutgoingEmail, long> _emails = new();
    private readonly RecordingOutbox _outbox = new();
    private readonly RecordingEvents _events = new();
    private readonly Guid _person = Guid.NewGuid();
    private readonly Seller _seller;
    private readonly PaymentAccount _account;
    private readonly Customer _customer;
    private long _nextId;

    public DisputeTests()
    {
        _seller = Seller.Create("Alpha", "BR", s_start.AddYears(-1));
        _seller.Id = 1;
        _account = PaymentAccount.Connect(_seller, "stripe", "creds", 1,
            new Dictionary<string, string> { ["publishable_key"] = "pk_test_abc" }, [PaymentMethodKind.Card], ["BRL"],
            _person, s_start);
        _account.Id = 1;
        _customer = Customer.Create(_seller, "ada@example.com", "Ada", "BR", null, s_start);

        foreach (var (name, role) in new[] { ("Ana", MemberRole.Owner), ("Bea", MemberRole.Admin), ("Cid", MemberRole.Viewer) })
        {
            var member = Member.Create(_seller, Guid.NewGuid(), name, $"{name.ToLowerInvariant()}@example.com", role,
                s_start);
            _seller.Members.Add(member);
            _members.CreateAsync(member).GetAwaiter().GetResult();
        }
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private Disputes Disputes() => new(_payments, _disputes, _subscriptions, _members, _emails, _outbox, _events,
        new TestTransactions(), _clock);

    private Payment Paid(PaymentAccount? account = null, bool plan = false)
    {
        var product = Product.Create(_seller, "Pro", null, plan ? ProductKind.Plan : ProductKind.OneOff, _person,
            s_start);
        var price = Price.Create(product,
            new PriceTerms(4_990, null, plan ? PriceInterval.Monthly : null, null, false), _person, s_start);
        var checkout = Checkout.Open(Integration.Create(_seller, "App", _person, s_start), new CheckoutTerms(price, 1,
            null, null, "ada@example.com", null, new Dictionary<string, string>(), "https://app.example.com/ok",
            "https://app.example.com/back", s_start.AddHours(2)), s_start);
        checkout.SetCustomerDetails("ada@example.com", "Ada", "BR", null);
        var bill = Bill.ForCheckout(checkout, _customer, s_start);

        if (plan)
        {
            var subscription = Subscription.Start(checkout, _customer, null, false, s_start);
            bill.BelongTo(subscription);
            _subscriptions.CreateAsync(subscription).GetAwaiter().GetResult();
        }

        var payment = Payment.Start(bill, account ?? _account, Guid.NewGuid(), s_start);
        payment.Id = ++_nextId;
        payment.Succeed($"pi_{_nextId}", s_start);
        _payments.CreateAsync(payment).GetAwaiter().GetResult();

        return payment;
    }

    private Task<EventApplication?> NotifyAsync(GatewayEventTypes type, Payment payment, string disputeId = "du_1",
        GatewayDisputeOutcomes? outcome = null) =>
        Disputes().ApplyAsync(_account, new GatewayEvent($"evt_{Guid.NewGuid():N}", type, payment.CompanyReference!,
            _clock.GetUtcNow(), null, disputeId, outcome), Ct);

    [UnitFact]
    public async Task GivenAPaymentOfTheAccount_WhenADisputeOpens_ThenItIsRecordedAndOwnersAndAdminsEmailed()
    {
        // Arrange
        var payment = Paid();

        // Act
        var applied = await NotifyAsync(GatewayEventTypes.DisputeOpened, payment);

        // Assert
        Assert.Equal(EventApplication.Applied, applied);
        var dispute = Assert.Single(_disputes.Query());
        Assert.Equal((DisputeState.Open, "du_1", 4_990L), (dispute.State, dispute.CompanyReference, dispute.Amount));
        Assert.Equal("https://dashboard.stripe.com/test/disputes/du_1", dispute.CompanyUrl);
        Assert.Equal(["ana@example.com", "bea@example.com"], _outbox.Queued.Select(x => x.To).Order());
        Assert.All(_outbox.Queued, x => Assert.Contains("du_1", x.Body));
        Assert.Equal(2, _emails.Query().Count());
        Assert.Equal([EventTypes.DisputeOpened], _events.Types);
    }

    [UnitTheory]
    [InlineData(GatewayEventTypes.DisputeOpened)]
    [InlineData(GatewayEventTypes.DisputeUpdated)]
    public async Task GivenARecordedDispute_WhenItIsReportedAgain_ThenNothingMoreChanges(GatewayEventTypes type)
    {
        // Arrange
        var payment = Paid();
        await NotifyAsync(GatewayEventTypes.DisputeOpened, payment);

        // Act
        var applied = await NotifyAsync(type, payment);

        // Assert
        Assert.Equal(EventApplication.Applied, applied);
        Assert.Single(_disputes.Query());
        Assert.Equal(2, _outbox.Queued.Count);
        Assert.Equal([EventTypes.DisputeOpened], _events.Types);
    }

    [UnitFact]
    public async Task GivenAnUpdateOfAnUnrecordedDispute_WhenRead_ThenItIsRecordedOpen()
    {
        // Arrange
        var payment = Paid();

        // Act
        var applied = await NotifyAsync(GatewayEventTypes.DisputeUpdated, payment);

        // Assert
        Assert.Equal(EventApplication.Applied, applied);
        Assert.Equal(DisputeState.Open, Assert.Single(_disputes.Query()).State);
        Assert.Equal([EventTypes.DisputeOpened], _events.Types);
    }

    [UnitFact]
    public async Task GivenAPaymentOfAnotherAccount_WhenADisputeNamesIt_ThenNothingIsRecorded()
    {
        // Arrange
        var other = PaymentAccount.Connect(_seller, "stripe", "creds", 1, new Dictionary<string, string>(),
            [PaymentMethodKind.Card], ["BRL"], _person, s_start);
        other.Id = 2;
        var payment = Paid(other);

        // Act
        var applied = await NotifyAsync(GatewayEventTypes.DisputeOpened, payment);

        // Assert
        Assert.Equal(EventApplication.Unhandled, applied);
        Assert.Empty(_disputes.Query());
        Assert.Empty(_outbox.Queued);
        Assert.Empty(_events.Types);
    }

    [UnitFact]
    public async Task GivenAnOpenDisputeOnASubscriptionsPayment_WhenItIsLost_ThenTheSubscriptionIsSuspended()
    {
        // Arrange
        var payment = Paid(plan: true);
        await NotifyAsync(GatewayEventTypes.DisputeOpened, payment);

        // Act
        var applied = await NotifyAsync(GatewayEventTypes.DisputeClosed, payment,
            outcome: GatewayDisputeOutcomes.Lost);

        // Assert
        Assert.Equal(EventApplication.Applied, applied);
        Assert.Equal(DisputeState.Lost, Assert.Single(_disputes.Query()).State);
        var subscription = Assert.Single(_subscriptions.Query());
        Assert.Equal(SubscriptionState.Suspended, subscription.State);
        Assert.Equal(_clock.GetUtcNow().AddDays(_seller.SuspensionDays), subscription.SuspensionEndsAt);
        Assert.Equal([EventTypes.DisputeOpened, EventTypes.DisputeClosed, EventTypes.SubscriptionSuspended],
            _events.Types);
    }

    [UnitFact]
    public async Task GivenAnOpenDisputeOnASubscriptionsPayment_WhenItIsWon_ThenTheSubscriptionIsNotTouched()
    {
        // Arrange
        var payment = Paid(plan: true);
        await NotifyAsync(GatewayEventTypes.DisputeOpened, payment);

        // Act
        var applied = await NotifyAsync(GatewayEventTypes.DisputeClosed, payment,
            outcome: GatewayDisputeOutcomes.Won);

        // Assert
        Assert.Equal(EventApplication.Applied, applied);
        Assert.Equal(DisputeState.Won, Assert.Single(_disputes.Query()).State);
        Assert.Equal(SubscriptionState.Active, Assert.Single(_subscriptions.Query()).State);
        Assert.Equal([EventTypes.DisputeOpened, EventTypes.DisputeClosed], _events.Types);
    }

    [UnitFact]
    public async Task GivenACanceledSubscription_WhenItsPaymentsDisputeIsLost_ThenItStaysCanceled()
    {
        // Arrange
        var payment = Paid(plan: true);
        Assert.Single(_subscriptions.Query()).Cancel(s_start.AddDays(5));
        await NotifyAsync(GatewayEventTypes.DisputeOpened, payment);

        // Act
        await NotifyAsync(GatewayEventTypes.DisputeClosed, payment, outcome: GatewayDisputeOutcomes.Lost);

        // Assert
        Assert.Equal(SubscriptionState.Canceled, Assert.Single(_subscriptions.Query()).State);
        Assert.Equal([EventTypes.DisputeOpened, EventTypes.DisputeClosed], _events.Types);
    }

    [UnitFact]
    public async Task GivenNoRecordedDispute_WhenItsOutcomeArrives_ThenItIsRecordedAndClosedAtOnce()
    {
        // Arrange
        var payment = Paid();

        // Act
        var applied = await NotifyAsync(GatewayEventTypes.DisputeClosed, payment,
            outcome: GatewayDisputeOutcomes.Won);

        // Assert
        Assert.Equal(EventApplication.Applied, applied);
        var dispute = Assert.Single(_disputes.Query());
        Assert.Equal((DisputeState.Won, _clock.GetUtcNow()), (dispute.State, dispute.ClosedAt));
        Assert.Empty(_outbox.Queued);
        Assert.Equal([EventTypes.DisputeClosed], _events.Types);
    }

    [UnitFact]
    public async Task GivenAClosedDispute_WhenItsOutcomeArrivesAgain_ThenNothingMoreChanges()
    {
        // Arrange
        var payment = Paid();
        await NotifyAsync(GatewayEventTypes.DisputeClosed, payment, outcome: GatewayDisputeOutcomes.Lost);

        // Act
        var applied = await NotifyAsync(GatewayEventTypes.DisputeClosed, payment,
            outcome: GatewayDisputeOutcomes.Won);

        // Assert
        Assert.Equal(EventApplication.Applied, applied);
        Assert.Equal(DisputeState.Lost, Assert.Single(_disputes.Query()).State);
        Assert.Equal([EventTypes.DisputeClosed], _events.Types);
    }

    [UnitFact]
    public async Task GivenAnotherKindOfEvent_WhenRead_ThenDisputesLeaveItToOthers()
    {
        // Arrange
        var payment = Paid();

        // Act
        var applied = await Disputes().ApplyAsync(_account, new GatewayEvent("evt_1",
            GatewayEventTypes.PaymentSucceeded, payment.CompanyReference!, _clock.GetUtcNow()), Ct);

        // Assert
        Assert.Null(applied);
    }
}
