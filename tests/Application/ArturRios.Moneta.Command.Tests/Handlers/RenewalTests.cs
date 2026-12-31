using ArturRios.Billing.Gateway;
using ArturRios.Billing.Testing;
using ArturRios.Moneta.Command.Emails;
using ArturRios.Moneta.Command.Handlers;
using ArturRios.Moneta.Command.Input;
using ArturRios.Moneta.Command.Jobs;
using ArturRios.Moneta.Command.Output;
using ArturRios.Moneta.Command.Tests.Support;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Shared.Apps;
using ArturRios.Moneta.Shared.Checkouts;
using ArturRios.Moneta.Shared.Messages;
using ArturRios.Output;
using ArturRios.Util.Test.Attributes;
using ArturRios.Util.Test.Mock;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace ArturRios.Moneta.Command.Tests.Handlers;

/// <summary>
///     UC-26: the scheduler renews a subscription, charging its default method and then its backup; UC-27: it retries a
///     failed renewal, suspends the subscription, and cancels it at the end of the suspension period.
/// </summary>
public class RenewalTests
{
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2027, 1, 15, 10, 0, 0, TimeSpan.Zero));
    private readonly AsyncFakeRepository<Subscription, long> _subscriptions = new();
    private readonly AsyncFakeRepository<Bill, long> _bills = new();
    private readonly AsyncFakeRepository<Payment, long> _payments = new();
    private readonly AsyncFakeRepository<OutgoingEmail, long> _emails = new();
    private readonly AsyncFakeRepository<PaymentAccount, long> _accounts = new();
    private readonly AsyncFakeRepository<CompanyNotification, long> _notifications = new();
    private readonly AsyncFakeRepository<Checkout, long> _checkouts = new();
    private readonly AsyncFakeRepository<PaymentOrderEntry, long> _orders = new();
    private readonly AsyncFakeRepository<Customer, long> _customers = new();
    private readonly AsyncFakeRepository<PaymentMethod, long> _methods = new();
    private readonly AccountGateways _gateways = new();
    private readonly RecordingEvents _events = new();
    private readonly RecordingOutbox _outbox = new();
    private readonly Guid _person = Guid.NewGuid();
    private readonly Seller _seller;
    private readonly PaymentAccount _first;
    private readonly PaymentAccount _second;
    private readonly Customer _customer;

    public RenewalTests()
    {
        _seller = Seller.Create("Alpha", "BR", _clock.GetUtcNow().AddYears(-1));
        _first = Account("first");
        _second = Account("second");
        _customer = Customer.Create(_seller, "ada@example.com", "Ada", "BR", null, _clock.GetUtcNow());
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private FakePaymentGateway First => _gateways.For(_first);

    private FakePaymentGateway Second => _gateways.For(_second);

    private PaymentAccount Account(string name)
    {
        var account = PaymentAccount.Connect(_seller, name, "creds", 1, new Dictionary<string, string>(),
            [PaymentMethodKind.Card], ["BRL", "USD"], _person, _clock.GetUtcNow());
        _accounts.CreateAsync(account).GetAwaiter().GetResult();

        return account;
    }

    private PaymentMethod Card(PaymentAccount account, string token)
    {
        var card = PaymentMethod.Card(_customer, account, token, $"cus_{account.Company}", "visa", "4242", 12, 2030,
            "BR", _clock.GetUtcNow());
        _methods.CreateAsync(card).GetAwaiter().GetResult();

        return card;
    }

    private Renewals Renewals() => new(_subscriptions, _bills, _payments, _emails, _gateways, _events, _outbox,
        new TestLinks(), new TestTransactions(), _clock,
        new SubscriptionChanges(_subscriptions, _bills, _payments, new AsyncFakeRepository<Price, long>(),
            new AsyncFakeRepository<Coupon, long>(), _gateways, _events, new TestTransactions(), _clock));

    private RenewSubscriptionsJob Job() => new(Renewals(), _clock, NullLogger<RenewSubscriptionsJob>.Instance);

    private Task RunAsync() => Job().RunAsync(Ct);

    private Task SettleAsync() =>
        new SettlePaymentsJob(new CheckoutPayments(new CheckoutPages(_checkouts, _orders,
                new AsyncFakeRepository<ManualPix, long>(), _customers, _clock), _checkouts,
                _customers, _methods, _subscriptions, _bills, _payments, _gateways, _events, new TestLinks(),
                new TestTransactions(), _clock), Renewals(), _clock, NullLogger<SettlePaymentsJob>.Instance)
            .RunAsync(Ct);

    private Task<DataOutput<NotificationCommandOutput?>> ReceiveAsync(PaymentAccount account,
        GatewayNotification notification) =>
        new ReceiveNotificationCommandHandler(_accounts, _notifications, _gateways,
                new CheckoutPayments(new CheckoutPages(_checkouts, _orders,
                new AsyncFakeRepository<ManualPix, long>(), _customers, _clock), _checkouts, _customers, _methods,
                    _subscriptions, _bills, _payments, _gateways, _events, new TestLinks(), new TestTransactions(),
                    _clock), Renewals(), TestSetups.None(_gateways, _clock), TestSetups.NoRemovals(_gateways, _clock),
                TestSetups.NoUpdates(_gateways, _clock), TestSetups.NoRefunds(_gateways, _clock),
                TestSetups.NoDisputes(_clock), _clock,
                NullLogger<ReceiveNotificationCommandHandler>.Instance)
            .HandleAsync(new ReceiveNotificationCommand
            {
                Company = account.Company,
                AccountId = account.PublicId,
                Headers = notification.Headers,
                Body = notification.Body
            }, Ct);

    /// <summary>A subscription started now, its period ending a month from now; or a trial.</summary>
    private async Task<Subscription> SubscribeAsync(PaymentMethod? defaultMethod, PaymentMethod? backupMethod = null,
        PriceInterval interval = PriceInterval.Monthly, int? trial = null, int quantity = 1, Coupon? coupon = null)
    {
        var product = Product.Create(_seller, "Pro", null, ProductKind.Plan, _person, _clock.GetUtcNow());
        var price = Price.Create(product, new PriceTerms(1000, 300, interval, trial, quantity > 1), _person,
            _clock.GetUtcNow());
        var checkout = Checkout.Open(Integration.Create(_seller, "App", _person, _clock.GetUtcNow()),
            new CheckoutTerms(price, quantity, coupon, null, "ada@example.com", null, new Dictionary<string, string>(),
                "https://app.example.com/ok", "https://app.example.com/back", _clock.GetUtcNow().AddHours(2)),
            _clock.GetUtcNow());
        checkout.SetCustomerDetails("ada@example.com", "Ada", "BR", null);
        var subscription = Subscription.Start(checkout, _customer, defaultMethod, trial is not null,
            _clock.GetUtcNow());
        subscription.UseMethods(defaultMethod, backupMethod);
        await _subscriptions.CreateAsync(subscription, Ct);

        return subscription;
    }

    private Bill RenewalBill(Subscription subscription) =>
        Assert.Single(_bills.Query(), x => x.Subscription == subscription && x.Reason == BillReason.Renewal);

    private void ToPeriodEnd(Subscription subscription) =>
        _clock.SetUtcNow(subscription.CurrentPeriodEnd.AddMinutes(1));

    private static GatewayResult<GatewayPayment> PaymentIn(GatewayPaymentStates state, string id = "pi_1") =>
        GatewayResult<GatewayPayment>.Succeeded(new GatewayPayment
        {
            PaymentId = id,
            Amount = new Money(1000, "BRL"),
            State = state
        });

    // Main flow, steps 2, 3 and 7.

    [UnitFact]
    public async Task GivenAnActiveSubscriptionWhosePeriodEnded_WhenTheSchedulerRuns_ThenItsDefaultCardPaysTheNextPeriod()
    {
        // Given
        var card = Card(_first, "pm_first");
        var subscription = await SubscribeAsync(card, quantity: 2);
        var ended = subscription.CurrentPeriodEnd;
        ToPeriodEnd(subscription);

        // When
        await RunAsync();

        // Then
        var bill = RenewalBill(subscription);
        var payment = Assert.Single(_payments.Query());
        Assert.Equal((BillState.Paid, 2000L, ended), (bill.State, bill.Total, bill.PeriodStart!.Value));
        Assert.Equal((PaymentState.Succeeded, 1, 2000L), (payment.State, payment.Attempt, payment.Amount));
        Assert.Same(card, payment.PaymentMethod);
        Assert.Same(_first, payment.PaymentAccount);
        Assert.Equal(SubscriptionState.Active, subscription.State);
        Assert.Equal((ended, bill.PeriodEnd!.Value), (subscription.CurrentPeriodStart, subscription.CurrentPeriodEnd));
        Assert.Equal([EventTypes.BillPaid, EventTypes.SubscriptionRenewed], _events.Types);
        var renewed = Assert.IsType<AppSubscriptionView>(_events.Recorded[1].Data);
        Assert.True(renewed.GivesAccess);
        var call = Assert.Single(First.Calls, x => x.Operation == GatewayOperations.ChargeSavedMethod);
        var request = Assert.IsType<SavedMethodCharge>(call.Request);
        Assert.Equal(("pm_first", "cus_first", 2000L, "BRL"),
            (request.MethodToken, request.CustomerToken, request.Amount.Amount, request.Amount.CurrencyCode));
        Assert.Equal((payment.PublicId.ToString(), payment.IdempotencyKey.ToString()),
            (request.Reference, request.IdempotencyKey));
        Assert.Empty(_outbox.Queued);
    }

    [UnitFact]
    public async Task GivenATrialThatEnded_WhenTheSchedulerRuns_ThenItsFirstPeriodIsBilledAndItBecomesActive()
    {
        // Given
        var subscription = await SubscribeAsync(Card(_first, "pm_first"), trial: 14);
        var trialEnd = subscription.TrialEnd!.Value;
        ToPeriodEnd(subscription);

        // When
        await RunAsync();

        // Then
        Assert.Equal(SubscriptionState.Active, subscription.State);
        Assert.Equal(trialEnd, subscription.CurrentPeriodStart);
        Assert.Null(subscription.TrialEnd);
        Assert.Equal(BillState.Paid, RenewalBill(subscription).State);
    }

    [UnitFact]
    public async Task GivenAPeriodNotEnded_WhenTheSchedulerRuns_ThenNothingIsBilled()
    {
        // Given
        var subscription = await SubscribeAsync(Card(_first, "pm_first"));
        _clock.SetUtcNow(subscription.CurrentPeriodEnd.AddSeconds(-1));

        // When
        await RunAsync();

        // Then
        Assert.Empty(_bills.Query());
        Assert.Empty(First.Calls);
    }

    [UnitFact]
    public async Task GivenARenewalPaid_WhenTheSchedulerRunsAgain_ThenTheSamePeriodIsNotBilledTwice()
    {
        // Given
        var subscription = await SubscribeAsync(Card(_first, "pm_first"));
        ToPeriodEnd(subscription);
        await RunAsync();

        // When
        await RunAsync();

        // Then
        Assert.Single(_bills.Query());
        Assert.Single(First.Calls, x => x.Operation == GatewayOperations.ChargeSavedMethod);
    }

    // FR-SB-04: the backup at once.

    [UnitTheory]
    [InlineData("declined")]
    [InlineData("needs-customer")]
    [InlineData("company-failure")]
    [InlineData("failed-payment")]
    public async Task GivenTheDefaultCardFails_WhenTheSchedulerRuns_ThenTheBackupIsChargedAtItsOwnAccountAtOnce(
        string failure)
    {
        // Given
        var subscription = await SubscribeAsync(Card(_first, "pm_first"), Card(_second, "pm_second"));
        First.Script(GatewayOperations.ChargeSavedMethod, failure switch
        {
            "declined" => GatewayResult<GatewayPayment>.Declined("card_declined"),
            "needs-customer" => GatewayResult<GatewayPayment>.NeedsCustomer("pi_secret",
                new GatewayPayment
                {
                    PaymentId = "pi_3ds",
                    Amount = new Money(1000, "BRL"),
                    State = GatewayPaymentStates.NeedsCustomer
                }),
            "company-failure" => GatewayResult<GatewayPayment>.Unavailable("down", outcomeUnknown: false),
            _ => PaymentIn(GatewayPaymentStates.Failed)
        });
        ToPeriodEnd(subscription);

        // When
        await RunAsync();

        // Then
        var failed = Assert.Single(_payments.Query(), x => x.PaymentAccount == _first);
        var paid = Assert.Single(_payments.Query(), x => x.PaymentAccount == _second);
        Assert.Equal(PaymentState.Failed, failed.State);
        Assert.Equal(failure == "company-failure" ? PaymentFailureKind.CompanyFailure : PaymentFailureKind.Decline,
            failed.FailureKind);
        Assert.Equal(PaymentState.Succeeded, paid.State);
        Assert.NotEqual(failed.IdempotencyKey, paid.IdempotencyKey);
        Assert.Equal(BillState.Paid, RenewalBill(subscription).State);
        Assert.Equal(SubscriptionState.Active, subscription.State);
        Assert.Equal([EventTypes.PaymentFailed, EventTypes.BillPaid, EventTypes.SubscriptionRenewed], _events.Types);
        Assert.Single(Second.Calls, x => x.Operation == GatewayOperations.ChargeSavedMethod);
    }

    [UnitFact]
    public async Task GivenTheIssuerAsksForAuthentication_WhenTheDefaultIsCharged_ThenTheFailureSaysOnlyTheCustomerCanPay()
    {
        // Given
        var subscription = await SubscribeAsync(Card(_first, "pm_first"));
        First.Script(GatewayOperations.ChargeSavedMethod, GatewayResult<GatewayPayment>.NeedsCustomer("pi_secret"));
        ToPeriodEnd(subscription);

        // When
        await RunAsync();

        // Then
        var payment = Assert.Single(_payments.Query());
        Assert.Equal((PaymentFailureKind.Decline, Command.Handlers.Renewals.NeedsCustomerReason),
            (payment.FailureKind!.Value, payment.FailureReason));
        Assert.Equal(SubscriptionState.PastDue, subscription.State);
    }

    // AF-01, AF-07: no method pays the bill.

    [UnitFact]
    public async Task GivenTheDefaultAndTheBackupAreDeclined_WhenTheSchedulerRuns_ThenTheSubscriptionIsPastDueAndTheCustomerGetsThePayLink()
    {
        // Given
        var subscription = await SubscribeAsync(Card(_first, "pm_first"), Card(_second, "pm_second"));
        First.Script(GatewayOperations.ChargeSavedMethod, GatewayResult<GatewayPayment>.Declined("card_declined"));
        Second.Script(GatewayOperations.ChargeSavedMethod, GatewayResult<GatewayPayment>.Declined("expired_card"));
        var ended = subscription.CurrentPeriodEnd;
        ToPeriodEnd(subscription);

        // When
        await RunAsync();

        // Then
        var bill = RenewalBill(subscription);
        Assert.Equal(BillState.Open, bill.State);
        Assert.All(_payments.Query(), x => Assert.Equal(PaymentState.Failed, x.State));
        Assert.Equal(["card_declined", "expired_card"], _payments.Query().OrderBy(x => x.Id).Select(x => x.FailureReason));
        Assert.Equal(SubscriptionState.PastDue, subscription.State);
        Assert.True(subscription.GivesAccess);
        Assert.Equal((ended, bill.PeriodEnd!.Value), (subscription.CurrentPeriodStart, subscription.CurrentPeriodEnd));
        Assert.Equal([EventTypes.PaymentFailed, EventTypes.PaymentFailed, EventTypes.SubscriptionPastDue], _events.Types);
        var failed = Assert.IsType<AppPaymentView>(_events.Recorded[0].Data);
        Assert.Equal((bill.PublicId, "card_declined", 1), (failed.BillId, failed.FailureReason, failed.Attempt));
        var email = Assert.Single(_outbox.Queued);
        Assert.Equal("ada@example.com", email.To);
        Assert.Contains($"https://ui.example.com/bills/{bill.PublicId}", email.Body);
        Assert.Single(_emails.Query());
        Assert.Single(_outbox.Tried);
    }

    [UnitFact]
    public async Task GivenAPastDueSubscription_WhenTheSchedulerRunsAgain_ThenItIsNotChargedNorEmailedAgain()
    {
        // Given
        var subscription = await SubscribeAsync(Card(_first, "pm_first"));
        First.Script(GatewayOperations.ChargeSavedMethod, GatewayResult<GatewayPayment>.Declined("card_declined"));
        ToPeriodEnd(subscription);
        await RunAsync();

        // When
        _clock.Advance(TimeSpan.FromHours(1));
        await RunAsync();

        // Then
        Assert.Single(_payments.Query());
        Assert.Single(_outbox.Queued);
    }

    [UnitFact]
    public async Task GivenNoSavedMethod_WhenThePeriodEnds_ThenTheBillIsEmailedToBePaidAndNothingIsCharged()
    {
        // Given
        var subscription = await SubscribeAsync(null);
        ToPeriodEnd(subscription);

        // When
        await RunAsync();

        // Then
        var bill = RenewalBill(subscription);
        Assert.Empty(_payments.Query());
        Assert.Empty(First.Calls);
        Assert.Equal(SubscriptionState.PastDue, subscription.State);
        Assert.Equal([EventTypes.SubscriptionPastDue], _events.Types);
        Assert.Contains($"bills/{bill.PublicId}", Assert.Single(_outbox.Queued).Body);
    }

    [UnitTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task GivenTheDefaultIsNoLongerUsable_WhenThePeriodEnds_ThenTheBackupIsCharged(bool accountRemoved)
    {
        // Given
        var unusable = Card(_first, "pm_first");
        var subscription = await SubscribeAsync(unusable, Card(_second, "pm_second"));

        if (accountRemoved)
        {
            _first.Remove(_person, _clock.GetUtcNow());
        }
        else
        {
            unusable.MarkUnusable();
        }

        ToPeriodEnd(subscription);

        // When
        await RunAsync();

        // Then
        Assert.Empty(First.Calls);
        Assert.Same(_second, Assert.Single(_payments.Query()).PaymentAccount);
        Assert.Equal(SubscriptionState.Active, subscription.State);
    }

    [UnitFact]
    public async Task GivenACouponThatMakesTheBillFree_WhenThePeriodEnds_ThenItIsPaidWithoutACharge()
    {
        // Given
        var subscription = await SubscribeAsync(Card(_first, "pm_first"), coupon: Coupon.Create(_seller,
            new CouponTerms("FREE", 100m, null, null, CouponDuration.Forever, null, null, null), [], _person,
            _clock.GetUtcNow()));
        ToPeriodEnd(subscription);

        // When
        await RunAsync();

        // Then
        Assert.Equal((BillState.Paid, 0L), (RenewalBill(subscription).State, RenewalBill(subscription).Total));
        Assert.Empty(_payments.Query());
        Assert.Empty(First.Calls);
        Assert.Equal(SubscriptionState.Active, subscription.State);
    }

    // AF-03 (FR-GW-16): an outcome the company left unknown.

    [UnitFact]
    public async Task GivenTheDefaultsOutcomeIsUnknown_WhenTheSchedulerRuns_ThenNothingElseIsChargedUntilItIsSettled()
    {
        // Given
        var subscription = await SubscribeAsync(Card(_first, "pm_first"), Card(_second, "pm_second"));
        First.ScriptActedButUnknown(GatewayOperations.ChargeSavedMethod);
        var ended = subscription.CurrentPeriodEnd;
        ToPeriodEnd(subscription);

        // When
        await RunAsync();
        _clock.Advance(TimeSpan.FromMinutes(1));
        await RunAsync();
        await SettleAsync();

        // Then
        Assert.Equal(PaymentState.Pending, Assert.Single(_payments.Query()).State);
        Assert.Empty(Second.Calls);
        Assert.Equal(BillState.Open, RenewalBill(subscription).State);
        Assert.Equal((SubscriptionState.Active, ended), (subscription.State, subscription.CurrentPeriodEnd));
        Assert.True(subscription.GivesAccess);
        Assert.Empty(_events.Types);
    }

    [UnitFact]
    public async Task GivenAPaymentWhoseOutcomeIsUnknown_WhenTheBillIsAdvancedAgain_ThenNoOtherMethodIsCharged()
    {
        // Given
        var subscription = await SubscribeAsync(Card(_first, "pm_first"), Card(_second, "pm_second"));
        First.ScriptActedButUnknown(GatewayOperations.ChargeSavedMethod);
        ToPeriodEnd(subscription);
        await RunAsync();

        // When
        await Renewals().AdvanceAsync(RenewalBill(subscription), attempt: 1, Ct);

        // Then
        Assert.Empty(Second.Calls);
        Assert.Single(_payments.Query());
    }

    [UnitFact]
    public async Task GivenAnUnknownOutcomeTheCompanyNeverTook_WhenTheSearchDelayPasses_ThenTheBackupIsCharged()
    {
        // Given
        var subscription = await SubscribeAsync(Card(_first, "pm_first"), Card(_second, "pm_second"));
        First.ScriptActedButUnknown(GatewayOperations.ChargeSavedMethod);
        First.Script(GatewayOperations.FindPayment, GatewayResult<GatewayPayment?>.Succeeded(null));
        ToPeriodEnd(subscription);
        await RunAsync();

        // When
        _clock.Advance(SettlePaymentsJob.SearchDelay);
        await SettleAsync();

        // Then
        var unknown = Assert.Single(_payments.Query(), x => x.PaymentAccount == _first);
        Assert.Equal((PaymentState.Failed, PaymentFailureKind.CompanyFailure),
            (unknown.State, unknown.FailureKind!.Value));
        Assert.Contains(First.Calls, call => call.Operation == GatewayOperations.FindPayment);
        Assert.Equal(PaymentState.Succeeded, Assert.Single(_payments.Query(), x => x.PaymentAccount == _second).State);
        Assert.Equal(SubscriptionState.Active, subscription.State);
    }

    [UnitFact]
    public async Task GivenAnUnknownOutcomeTheCompanyCharged_WhenTheSearchDelayPasses_ThenTheBillIsPaidAndTheBackupIsNotCharged()
    {
        // Given
        var subscription = await SubscribeAsync(Card(_first, "pm_first"), Card(_second, "pm_second"));
        First.ScriptActedButUnknown(GatewayOperations.ChargeSavedMethod);
        First.Script(GatewayOperations.FindPayment, PaymentIn(GatewayPaymentStates.Succeeded, "pi_found"));
        ToPeriodEnd(subscription);
        await RunAsync();

        // When
        _clock.Advance(SettlePaymentsJob.SearchDelay);
        await SettleAsync();

        // Then
        var payment = Assert.Single(_payments.Query());
        Assert.Equal((PaymentState.Succeeded, "pi_found"), (payment.State, payment.CompanyReference));
        Assert.Empty(Second.Calls);
        Assert.Equal(BillState.Paid, RenewalBill(subscription).State);
        Assert.Equal([EventTypes.BillPaid, EventTypes.SubscriptionRenewed], _events.Types);
    }

    [UnitFact]
    public async Task GivenAChargeTheCompanyLeftPending_WhenItsPaymentIsReadLater_ThenTheBillIsPaid()
    {
        // Given
        var subscription = await SubscribeAsync(Card(_first, "pm_first"));
        First.Script(GatewayOperations.ChargeSavedMethod, PaymentIn(GatewayPaymentStates.Pending, "pi_pending"));
        First.Script(GatewayOperations.GetPayment, PaymentIn(GatewayPaymentStates.Succeeded, "pi_pending"));
        ToPeriodEnd(subscription);
        await RunAsync();
        Assert.Equal("pi_pending", Assert.Single(_payments.Query()).CompanyReference);

        // When
        _clock.Advance(SettlePaymentsJob.SearchDelay);
        await SettleAsync();

        // Then
        Assert.Equal(PaymentState.Succeeded, Assert.Single(_payments.Query()).State);
        Assert.Equal(SubscriptionState.Active, subscription.State);
    }

    [UnitFact]
    public async Task GivenTheCompanyCannotBeAsked_WhenTheSettleJobRuns_ThenThePaymentStaysPending()
    {
        // Given
        var subscription = await SubscribeAsync(Card(_first, "pm_first"), Card(_second, "pm_second"));
        First.ScriptActedButUnknown(GatewayOperations.ChargeSavedMethod);
        First.Script(GatewayOperations.FindPayment, GatewayResult<GatewayPayment?>.Unavailable("down"));
        ToPeriodEnd(subscription);
        await RunAsync();

        // When
        _clock.Advance(SettlePaymentsJob.SearchDelay);
        await SettleAsync();

        // Then
        Assert.Equal(PaymentState.Pending, Assert.Single(_payments.Query()).State);
        Assert.Empty(Second.Calls);
    }

    [UnitTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task GivenAnUnknownOutcome_WhenTheCompanysNotificationArrives_ThenItSettlesTheRenewalOnce(
        bool succeeded)
    {
        // Given
        var subscription = await SubscribeAsync(Card(_first, "pm_first"), Card(_second, "pm_second"));
        First.ScriptActedButUnknown(GatewayOperations.ChargeSavedMethod);
        ToPeriodEnd(subscription);
        await RunAsync();
        var payment = Assert.Single(_payments.Query());
        var notification = First.Notify(
            succeeded ? GatewayEventTypes.PaymentSucceeded : GatewayEventTypes.PaymentFailed, "pi_event",
            payment.PublicId.ToString(), _clock.GetUtcNow());

        // When
        var applied = await ReceiveAsync(_first, notification);
        var repeated = await ReceiveAsync(_first, notification);

        // Then
        Assert.Equal([NotificationMessages.Applied], applied.Messages);
        Assert.Equal([NotificationMessages.Applied], repeated.Messages);
        Assert.Equal(succeeded ? PaymentState.Succeeded : PaymentState.Failed, payment.State);
        Assert.Equal("pi_event", payment.CompanyReference);
        Assert.Equal(BillState.Paid, RenewalBill(subscription).State);
        Assert.Equal(succeeded ? 0 : 1, Second.Calls.Count(x => x.Operation == GatewayOperations.ChargeSavedMethod));
        Assert.Equal(SubscriptionState.Active, subscription.State);
    }

    // AF-02 (FR-PL-13): a suspended seller.

    [UnitFact]
    public async Task GivenASuspendedSeller_WhenThePeriodEnds_ThenNothingRunsUntilTheSellerIsReactivated()
    {
        // Given
        var subscription = await SubscribeAsync(Card(_first, "pm_first"), interval: PriceInterval.Yearly);
        _seller.State = SellerState.Suspended;
        _clock.SetUtcNow(subscription.CurrentPeriodEnd.AddDays(-5));
        await RunAsync();
        ToPeriodEnd(subscription);
        await RunAsync();
        Assert.Empty(_bills.Query());
        Assert.Empty(_outbox.Queued);

        // When
        _seller.State = SellerState.Active;
        await RunAsync();

        // Then
        Assert.Equal(BillState.Paid, RenewalBill(subscription).State);
    }

    // AF-04: canceling at the end of the period.

    [UnitFact]
    public async Task GivenASubscriptionSetToCancelAtItsPeriodEnd_WhenThePeriodEnds_ThenItIsCanceledWithoutABill()
    {
        // Given
        var subscription = await SubscribeAsync(Card(_first, "pm_first"));
        subscription.SetCancelAtPeriodEnd(true);
        ToPeriodEnd(subscription);

        // When
        await RunAsync();

        // Then
        Assert.Equal(SubscriptionState.Canceled, subscription.State);
        Assert.Equal(_clock.GetUtcNow(), subscription.CanceledAt);
        Assert.Empty(_bills.Query());
        Assert.Empty(First.Calls);
        Assert.Equal([EventTypes.SubscriptionCanceled], _events.Types);
        Assert.False(Assert.IsType<AppSubscriptionView>(_events.Recorded[0].Data).GivesAccess);
        Assert.Contains("cancelada", Assert.Single(_outbox.Queued).Subject);
    }

    [UnitFact]
    public async Task GivenAPastDueSubscriptionSetToCancel_WhenItsPeriodEnds_ThenItIsCanceledAndItsOpenBillVoided()
    {
        // Given
        var subscription = await SubscribeAsync(null);
        ToPeriodEnd(subscription);
        await RunAsync();
        subscription.SetCancelAtPeriodEnd(true);
        ToPeriodEnd(subscription);

        // When
        await RunAsync();

        // Then
        Assert.Equal(SubscriptionState.Canceled, subscription.State);
        Assert.Equal(BillState.Void, RenewalBill(subscription).State);
    }

    // FR-SB-09: the trial's end is announced.

    [UnitFact]
    public async Task GivenATrialEndingInThreeDays_WhenTheSchedulerRuns_ThenTheAppIsToldOnce()
    {
        // Given
        var subscription = await SubscribeAsync(Card(_first, "pm_first"), trial: 14);
        _clock.SetUtcNow(subscription.TrialEnd!.Value.AddDays(-3));

        // When
        await RunAsync();
        _clock.Advance(TimeSpan.FromDays(1));
        await RunAsync();

        // Then
        Assert.Equal([EventTypes.SubscriptionTrialEnding], _events.Types);
        Assert.Equal(SubscriptionState.Trialing, Assert.IsType<AppSubscriptionView>(_events.Recorded[0].Data).State);
        Assert.Empty(_bills.Query());
    }

    // FR-SB-08: the yearly renewal reminder.

    [UnitFact]
    public async Task GivenAYearlyRenewalInSevenDays_WhenTheSchedulerRuns_ThenTheCustomerIsRemindedOnce()
    {
        // Given
        var subscription = await SubscribeAsync(Card(_first, "pm_first"), interval: PriceInterval.Yearly);
        _clock.SetUtcNow(subscription.CurrentPeriodEnd.AddDays(-7));

        // When
        await RunAsync();
        _clock.Advance(TimeSpan.FromDays(1));
        await RunAsync();

        // Then
        var email = Assert.Single(_outbox.Queued);
        Assert.Equal("ada@example.com", email.To);
        Assert.Contains("Alpha", email.Subject);
        Assert.Contains("R$ 10,00", email.Body);
        Assert.Contains(SubscriptionEmails.Date(subscription.CurrentPeriodEnd, portuguese: true), email.Body);
        Assert.Empty(_events.Types);
    }

    [UnitFact]
    public async Task GivenAMonthlyRenewalInSevenDays_WhenTheSchedulerRuns_ThenNoReminderIsSent()
    {
        // Given
        var subscription = await SubscribeAsync(Card(_first, "pm_first"));
        _clock.SetUtcNow(subscription.CurrentPeriodEnd.AddDays(-7));

        // When
        await RunAsync();

        // Then
        Assert.Empty(_outbox.Queued);
    }

    // FR-EM-03: the customer's language.

    [UnitFact]
    public void GivenACustomerOutsideBrazil_WhenTheirBillIsEmailed_ThenItIsInEnglish()
    {
        var foreign = Customer.Create(_seller, "bob@example.com", "Bob", "US", null, _clock.GetUtcNow());
        var product = Product.Create(_seller, "Pro", null, ProductKind.Plan, _person, _clock.GetUtcNow());
        var price = Price.Create(product, new PriceTerms(1000, 1250, PriceInterval.Monthly, null, false), _person,
            _clock.GetUtcNow());
        var checkout = Checkout.Open(Integration.Create(_seller, "App", _person, _clock.GetUtcNow()),
            new CheckoutTerms(price, 1, null, null, "bob@example.com", null, new Dictionary<string, string>(),
                "https://app.example.com/ok", "https://app.example.com/back", _clock.GetUtcNow().AddHours(2)),
            _clock.GetUtcNow());
        checkout.SetCustomerDetails("bob@example.com", "Bob", "US", null);
        var subscription = Subscription.Start(checkout, foreign, null, false, _clock.GetUtcNow());
        var bill = subscription.BillNextPeriod();

        var email = SubscriptionEmails.PaymentDue(bill, new Uri("https://ui.example.com/bills/1"));

        Assert.Equal("Alpha: we could not charge your Pro subscription", email.Subject);
        Assert.Contains("USD 12.50", email.Body);
        Assert.Contains("Hello Bob", email.Body);
    }

    // UC-27: retries, suspension and the end.

    private DateTimeOffset _failedAt;

    /// <summary>A subscription whose renewal both cards declined; the clock just past its due date.</summary>
    private async Task<(Subscription Subscription, Bill Bill)> PastDueAsync(bool withCards = true)
    {
        var subscription = withCards
            ? await SubscribeAsync(Card(_first, "pm_first"), Card(_second, "pm_second"))
            : await SubscribeAsync(null);
        First.Script(GatewayOperations.ChargeSavedMethod, GatewayResult<GatewayPayment>.Declined("card_declined"));
        Second.Script(GatewayOperations.ChargeSavedMethod, GatewayResult<GatewayPayment>.Declined("card_declined"));
        ToPeriodEnd(subscription);
        await RunAsync();
        Assert.Equal(SubscriptionState.PastDue, subscription.State);
        _events.Recorded.Clear();
        _outbox.Queued.Clear();
        _failedAt = _clock.GetUtcNow();

        return (subscription, RenewalBill(subscription));
    }

    private int Charges(FakePaymentGateway gateway) =>
        gateway.Calls.Count(x => x.Operation == GatewayOperations.ChargeSavedMethod);

    [UnitFact]
    public async Task GivenAFailedRenewal_WhenADayPassesTheDueDate_ThenTheDefaultAndTheBackupAreRetried()
    {
        // Given
        var (subscription, bill) = await PastDueAsync();
        Assert.Equal((1, _failedAt.AddDays(1)), (bill.Attempts, bill.NextRetryAt!.Value));
        _clock.SetUtcNow(_failedAt.AddDays(1).AddSeconds(-1));
        await RunAsync();
        Assert.Equal((1, 1), (Charges(First), Charges(Second)));
        First.Script(GatewayOperations.ChargeSavedMethod, GatewayResult<GatewayPayment>.Declined("card_declined"));
        Second.Script(GatewayOperations.ChargeSavedMethod, GatewayResult<GatewayPayment>.Declined("card_declined"));

        // When
        _clock.SetUtcNow(_failedAt.AddDays(1));
        await RunAsync();

        // Then
        Assert.Equal((2, 2), (Charges(First), Charges(Second)));
        Assert.All(_payments.Query().Where(x => x.Attempt == 2), x => Assert.Equal(PaymentState.Failed, x.State));
        Assert.Equal(2, _payments.Query().Count(x => x.Attempt == 2));
        Assert.Equal(_failedAt.AddDays(3), bill.NextRetryAt);
        Assert.Equal(SubscriptionState.PastDue, subscription.State);
        Assert.Equal([EventTypes.PaymentFailed, EventTypes.PaymentFailed], _events.Types);
        Assert.Empty(_outbox.Queued);
    }

    [UnitFact]
    public async Task GivenARetryThatSucceeds_WhenItRuns_ThenTheSubscriptionIsActiveAgainAndTheAppIsTold()
    {
        // Given (AF-01)
        var (subscription, bill) = await PastDueAsync();
        _clock.SetUtcNow(_failedAt.AddDays(1));

        // When
        await RunAsync();

        // Then
        Assert.Equal((BillState.Paid, (DateTimeOffset?)null), (bill.State, bill.NextRetryAt));
        Assert.Equal(SubscriptionState.Active, subscription.State);
        Assert.Equal((bill.PeriodStart!.Value, bill.PeriodEnd!.Value),
            (subscription.CurrentPeriodStart, subscription.CurrentPeriodEnd));
        Assert.Equal([EventTypes.BillPaid, EventTypes.SubscriptionRenewed, EventTypes.SubscriptionReactivated],
            _events.Types);
        Assert.Equal(2, Assert.Single(_payments.Query(), x => x.State == PaymentState.Succeeded).Attempt);
    }

    [UnitFact]
    public async Task GivenEveryRetryDeclined_WhenTheSeventhDayPasses_ThenNoMoreRetriesAreMade()
    {
        // Given
        var (_, bill) = await PastDueAsync();
        First.Script(GatewayOperations.ChargeSavedMethod, GatewayResult<GatewayPayment>.Declined("card_declined"));
        Second.Script(GatewayOperations.ChargeSavedMethod, GatewayResult<GatewayPayment>.Declined("card_declined"));

        // When
        foreach (var day in new[] { 1, 3, 7, 10, 13 })
        {
            _clock.SetUtcNow(_failedAt.AddDays(day));
            await RunAsync();

            if (day < 7)
            {
                First.Script(GatewayOperations.ChargeSavedMethod,
                    GatewayResult<GatewayPayment>.Declined("card_declined"));
                Second.Script(GatewayOperations.ChargeSavedMethod,
                    GatewayResult<GatewayPayment>.Declined("card_declined"));
            }
        }

        // Then
        Assert.Equal((4, 4), (Charges(First), Charges(Second)));
        Assert.Equal([1, 2, 3, 4], _payments.Query().Select(x => x.Attempt).Distinct().Order());
        Assert.Equal((4, (DateTimeOffset?)null), (bill.Attempts, bill.NextRetryAt));
    }

    [UnitFact]
    public async Task GivenARetryTheCompanyFailsWithoutActing_WhenItRuns_ThenItIsACompanyFailureAndTheBackupIsCharged()
    {
        // Given (AF-02)
        var (subscription, bill) = await PastDueAsync();
        First.Script(GatewayOperations.ChargeSavedMethod,
            GatewayResult<GatewayPayment>.Unavailable("down", outcomeUnknown: false));
        _clock.SetUtcNow(_failedAt.AddDays(1));

        // When
        await RunAsync();

        // Then
        var failed = Assert.Single(_payments.Query(), x => x.Attempt == 2 && x.PaymentAccount == _first);
        Assert.Equal(PaymentFailureKind.CompanyFailure, failed.FailureKind);
        Assert.Equal(PaymentState.Succeeded,
            Assert.Single(_payments.Query(), x => x.Attempt == 2 && x.PaymentAccount == _second).State);
        Assert.Equal(SubscriptionState.Active, subscription.State);
    }

    [UnitFact]
    public async Task GivenARetryWhoseOutcomeIsUnknown_WhenTheNextRetryIsDue_ThenItWaitsUntilTheChargeIsSettled()
    {
        // Given (AF-02, FR-GW-16)
        var (_, bill) = await PastDueAsync();
        First.ScriptActedButUnknown(GatewayOperations.ChargeSavedMethod);
        _clock.SetUtcNow(_failedAt.AddDays(1));
        await RunAsync();

        // When
        _clock.SetUtcNow(_failedAt.AddDays(3));
        await RunAsync();

        // Then
        Assert.Equal(2, Charges(First));
        Assert.Equal(1, Charges(Second));
        Assert.Equal(2, bill.Attempts);
    }

    [UnitFact]
    public async Task GivenARetryWaitingOnTheCompany_WhenItsNotificationSaysPaid_ThenTheSubscriptionIsReactivated()
    {
        // Given (AF-03)
        var (subscription, bill) = await PastDueAsync();
        First.ScriptActedButUnknown(GatewayOperations.ChargeSavedMethod);
        _clock.SetUtcNow(_failedAt.AddDays(1));
        await RunAsync();
        var waiting = Assert.Single(_payments.Query(), x => x.State == PaymentState.Pending);
        var notification = First.Notify(GatewayEventTypes.PaymentSucceeded, "pi_retry", waiting.PublicId.ToString(),
            _clock.GetUtcNow());

        // When
        await ReceiveAsync(_first, notification);
        await ReceiveAsync(_first, notification);

        // Then
        Assert.Equal(SubscriptionState.Active, subscription.State);
        Assert.Equal([EventTypes.BillPaid, EventTypes.SubscriptionRenewed, EventTypes.SubscriptionReactivated],
            _events.Types);
    }

    [UnitFact]
    public async Task GivenABillUnpaidFourteenDaysAfterItsDueDate_WhenTheSchedulerRuns_ThenTheSubscriptionIsSuspended()
    {
        // Given
        var (subscription, bill) = await PastDueAsync(withCards: false);
        _seller.SuspensionDays = 20;
        _clock.SetUtcNow(bill.DueAt.AddDays(14).AddSeconds(-1));
        await RunAsync();
        Assert.Equal(SubscriptionState.PastDue, subscription.State);

        // When
        _clock.SetUtcNow(bill.DueAt.AddDays(14));
        await RunAsync();
        _clock.Advance(TimeSpan.FromHours(1));
        await RunAsync();

        // Then
        Assert.Equal(SubscriptionState.Suspended, subscription.State);
        Assert.False(subscription.GivesAccess);
        Assert.Equal(bill.DueAt.AddDays(34), subscription.SuspensionEndsAt);
        Assert.Equal([EventTypes.SubscriptionSuspended], _events.Types);
        var email = Assert.Single(_outbox.Queued);
        Assert.Contains("suspensa", email.Subject);
        Assert.Contains($"bills/{bill.PublicId}", email.Body);
        Assert.Equal(BillState.Open, bill.State);
    }

    [UnitFact]
    public async Task GivenASuspendedSubscription_WhenTheSuspensionPeriodEnds_ThenItIsCanceledAndItsBillVoided()
    {
        // Given
        var (subscription, bill) = await PastDueAsync(withCards: false);
        _clock.SetUtcNow(bill.DueAt.AddDays(14));
        await RunAsync();
        _events.Recorded.Clear();
        _outbox.Queued.Clear();
        _clock.SetUtcNow(subscription.SuspensionEndsAt!.Value.AddSeconds(-1));
        await RunAsync();
        Assert.Equal(SubscriptionState.Suspended, subscription.State);

        // When
        _clock.SetUtcNow(subscription.SuspensionEndsAt!.Value);
        await RunAsync();

        // Then
        Assert.Equal(SubscriptionState.Canceled, subscription.State);
        Assert.Equal(BillState.Void, bill.State);
        Assert.Equal([EventTypes.SubscriptionCanceled], _events.Types);
        Assert.Contains("cancelada", Assert.Single(_outbox.Queued).Subject);
    }

    [UnitFact]
    public async Task GivenARetryWhoseAnswerArrivesAfterTheSuspension_WhenItSaysPaid_ThenANewPeriodStartsThatDay()
    {
        // Given (BR-36)
        var (subscription, bill) = await PastDueAsync();
        First.ScriptActedButUnknown(GatewayOperations.ChargeSavedMethod);
        _clock.SetUtcNow(_failedAt.AddDays(1));
        await RunAsync();
        _clock.SetUtcNow(bill.DueAt.AddDays(14));
        await RunAsync();
        Assert.Equal(SubscriptionState.Suspended, subscription.State);
        var waiting = Assert.Single(_payments.Query(), x => x.State == PaymentState.Pending);
        var paidAt = bill.DueAt.AddDays(16);
        _clock.SetUtcNow(paidAt);

        // When
        await ReceiveAsync(_first, First.Notify(GatewayEventTypes.PaymentSucceeded, "pi_late",
            waiting.PublicId.ToString(), paidAt));

        // Then
        Assert.Equal(SubscriptionState.Active, subscription.State);
        Assert.Equal(paidAt, subscription.CurrentPeriodStart);
        Assert.Equal(paidAt.Day, subscription.AnchorDay);
        Assert.Null(subscription.SuspensionEndsAt);
    }

    [UnitFact]
    public async Task GivenAChargeStillPending_WhenTheSuspensionPeriodEnds_ThenTheCancellationWaitsForItsOutcome()
    {
        // Given
        var (subscription, bill) = await PastDueAsync();
        First.ScriptActedButUnknown(GatewayOperations.ChargeSavedMethod);
        _clock.SetUtcNow(_failedAt.AddDays(1));
        await RunAsync();
        _clock.SetUtcNow(bill.DueAt.AddDays(14));
        await RunAsync();
        var waiting = Assert.Single(_payments.Query(), x => x.State == PaymentState.Pending);

        // When
        _clock.SetUtcNow(subscription.SuspensionEndsAt!.Value);
        await RunAsync();

        // Then
        Assert.Equal((SubscriptionState.Suspended, BillState.Open), (subscription.State, bill.State));

        await ReceiveAsync(_first, First.Notify(GatewayEventTypes.PaymentFailed, "pi_lost",
            waiting.PublicId.ToString(), _clock.GetUtcNow()));
        await RunAsync();
        Assert.Equal(1, Charges(Second));
        Assert.Equal((SubscriptionState.Canceled, BillState.Void), (subscription.State, bill.State));
    }

    [UnitFact]
    public async Task GivenASuspendedSeller_WhenRetriesSuspensionsAndEndsComeDue_ThenNoneRunsUntilTheSellerIsReactivated()
    {
        // Given (AF-05)
        var (subscription, bill) = await PastDueAsync();
        _seller.State = SellerState.Suspended;

        // When
        _clock.SetUtcNow(bill.DueAt.AddDays(15));
        await RunAsync();

        // Then
        Assert.Equal((1, 1), (Charges(First), Charges(Second)));
        Assert.Equal(SubscriptionState.PastDue, subscription.State);

        _seller.State = SellerState.Active;
        await RunAsync();
        Assert.Equal(SubscriptionState.Active, subscription.State);
    }

    [UnitFact]
    public async Task GivenAPastDueSubscriptionWithoutCards_WhenItsRetriesComeDue_ThenNothingIsChargedAndItWaitsForSuspension()
    {
        // Given
        var (subscription, bill) = await PastDueAsync(withCards: false);

        // When
        _clock.SetUtcNow(_failedAt.AddDays(7));
        await RunAsync();

        // Then
        Assert.Empty(First.Calls);
        Assert.Empty(_events.Types);
        Assert.Equal(SubscriptionState.PastDue, subscription.State);
    }

    [UnitFact]
    public void GivenASuspendedCustomerOutsideBrazil_WhenEmailed_ThenTheEmailIsInEnglishWithTheCancellationDate()
    {
        var foreign = Customer.Create(_seller, "bob@example.com", "Bob", "US", null, _clock.GetUtcNow());
        var product = Product.Create(_seller, "Pro", null, ProductKind.Plan, _person, _clock.GetUtcNow());
        var price = Price.Create(product, new PriceTerms(1000, 1250, PriceInterval.Monthly, null, false), _person,
            _clock.GetUtcNow());
        var checkout = Checkout.Open(Integration.Create(_seller, "App", _person, _clock.GetUtcNow()),
            new CheckoutTerms(price, 1, null, null, "bob@example.com", null, new Dictionary<string, string>(),
                "https://app.example.com/ok", "https://app.example.com/back", _clock.GetUtcNow().AddHours(2)),
            _clock.GetUtcNow());
        checkout.SetCustomerDetails("bob@example.com", "Bob", "US", null);
        var subscription = Subscription.Start(checkout, foreign, null, false, _clock.GetUtcNow());
        var bill = subscription.BillNextPeriod();
        subscription.Suspend(new DateTimeOffset(2027, 3, 1, 0, 0, 0, TimeSpan.Zero), 30);

        var email = SubscriptionEmails.Suspended(bill, new Uri("https://ui.example.com/bills/1"));

        Assert.Equal("Alpha: your Pro subscription was suspended", email.Subject);
        Assert.Contains("canceled on March 31, 2027", email.Body);
        Assert.Contains("USD 12.50", email.Body);
    }
}
