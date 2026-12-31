using ArturRios.Billing.Gateway;
using ArturRios.Billing.Testing;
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

/// <summary>UC-20 AF-06, AF-07, AF-09 and AF-16: fallback across card accounts, unknown outcomes and notifications.</summary>
public class CheckoutFallbackAndSettlementTests
{
    private const string Token = "tok_visa";

    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 12, 14, 12, 0, 0, TimeSpan.Zero));
    private readonly AsyncFakeRepository<Checkout, long> _checkouts = new();
    private readonly AsyncFakeRepository<PaymentOrderEntry, long> _orders = new();
    private readonly AsyncFakeRepository<PaymentAccount, long> _accounts = new();
    private readonly AsyncFakeRepository<CompanyNotification, long> _notifications = new();
    private readonly AsyncFakeRepository<Customer, long> _customers = new();
    private readonly AsyncFakeRepository<PaymentMethod, long> _methods = new();
    private readonly AsyncFakeRepository<Subscription, long> _subscriptions = new();
    private readonly AsyncFakeRepository<Bill, long> _bills = new();
    private readonly AsyncFakeRepository<Payment, long> _payments = new();
    private readonly AccountGateways _gateways = new();
    private readonly RecordingEvents _events = new();
    private readonly Guid _person = Guid.NewGuid();
    private readonly Seller _seller;
    private readonly PaymentAccount _first;
    private readonly PaymentAccount _second;

    public CheckoutFallbackAndSettlementTests()
    {
        _seller = Seller.Create("Alpha", "BR", _clock.GetUtcNow().AddDays(-30));
        _first = Account("first");
        _second = Account("second");

        foreach (var currency in new[] { "BRL", "USD" })
        {
            foreach (var (account, position) in new[] { (_first, 1), (_second, 2) })
            {
                _orders.CreateAsync(new PaymentOrderEntry
                {
                    Method = PaymentMethodKind.Card,
                    Currency = currency,
                    PaymentAccount = account,
                    Position = position
                }).GetAwaiter().GetResult();
            }
        }
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private FakePaymentGateway First => _gateways.For(_first);

    private FakePaymentGateway Second => _gateways.For(_second);

    private PaymentAccount Account(string company)
    {
        var account = PaymentAccount.Connect(_seller, company, "creds", 1, new Dictionary<string, string>(),
            [PaymentMethodKind.Card], ["BRL", "USD"], _person, _clock.GetUtcNow());
        _accounts.CreateAsync(account).GetAwaiter().GetResult();

        return account;
    }

    private CheckoutPages Pages() => new(_checkouts, _orders, new AsyncFakeRepository<ManualPix, long>(), _customers, _clock);

    private CheckoutPayments Payments() => new(Pages(), _checkouts, _customers, _methods, _subscriptions, _bills,
        _payments, _gateways, _events, new TestLinks(), new TestTransactions(), _clock);

    private ManualPixPayments ManualPix() =>
        new(Pages(), Payments(), _payments, _checkouts, new TestTransactions(), _clock);

    private Renewals Renewals() => new(_subscriptions, _bills, _payments, new AsyncFakeRepository<OutgoingEmail, long>(),
        _gateways, _events, new RecordingOutbox(), new TestLinks(), new TestTransactions(), _clock,
        new SubscriptionChanges(_subscriptions, _bills, _payments, new AsyncFakeRepository<Price, long>(),
            new AsyncFakeRepository<Coupon, long>(), _gateways, _events, new TestTransactions(), _clock));

    private async Task<Checkout> OpenAsync(int? trial = null)
    {
        var product = Product.Create(_seller, "Pro", "The pro plan", ProductKind.Plan, _person, _clock.GetUtcNow());
        var price = Price.Create(product, new PriceTerms(1000, 300, PriceInterval.Monthly, trial, false), _person,
            _clock.GetUtcNow());
        var checkout = Checkout.Open(Integration.Create(_seller, "App", _person, _clock.GetUtcNow()),
            new CheckoutTerms(price, 1, null, null, "ada@example.com", "user-42", new Dictionary<string, string>(),
                "https://app.example.com/ok", "https://app.example.com/back", _clock.GetUtcNow().AddHours(2)),
            _clock.GetUtcNow());
        checkout.SetCustomerDetails("ada@example.com", "Ada", "BR", null);
        await _checkouts.CreateAsync(checkout, Ct);

        return checkout;
    }

    private Task<DataOutput<CheckoutPageCommandOutput?>> Entry(Checkout checkout) =>
        new PrepareCardEntryCommandHandler(Pages(), Payments(), _gateways)
            .HandleAsync(new PrepareCardEntryCommand { CheckoutId = checkout.PublicId }, Ct);

    private Task<DataOutput<CheckoutPageCommandOutput?>> Pay(Checkout checkout) =>
        new PayCheckoutCommandHandler(Pages(), Payments(), ManualPix())
            .HandleAsync(new PayCheckoutCommand { CheckoutId = checkout.PublicId, EntryToken = Token }, Ct);

    private async Task<DataOutput<CheckoutPageCommandOutput?>> EnterAndPayAsync(Checkout checkout)
    {
        var entry = await Entry(checkout);
        Assert.True(entry.Success, string.Join(", ", entry.Errors));

        return await Pay(checkout);
    }

    private Task Settle() =>
        new SettlePaymentsJob(Payments(), Renewals(), _clock, NullLogger<SettlePaymentsJob>.Instance).RunAsync(Ct);

    private Task<DataOutput<NotificationCommandOutput?>> Receive(PaymentAccount account,
        GatewayNotification notification, string? company = null) =>
        new ReceiveNotificationCommandHandler(_accounts, _notifications, _gateways, Payments(), Renewals(), TestSetups.None(_gateways, _clock), TestSetups.NoRemovals(_gateways, _clock),
                TestSetups.NoUpdates(_gateways, _clock), TestSetups.NoRefunds(_gateways, _clock),
                TestSetups.NoDisputes(_clock), _clock,
                NullLogger<ReceiveNotificationCommandHandler>.Instance)
            .HandleAsync(new ReceiveNotificationCommand
            {
                Company = company ?? account.Company,
                AccountId = account.PublicId,
                Headers = notification.Headers,
                Body = notification.Body
            }, Ct);

    private Payment PaymentAt(PaymentAccount account) => _payments.Query().Single(x => x.PaymentAccount == account);

    // AF-06 and AF-07: fallback across the card order (FR-CK-10).

    [UnitFact]
    public async Task GivenTheFirstAccountDidNotAct_WhenTheCustomerEntersTheCardAgain_ThenTheNextAccountTakesIt()
    {
        // Given
        var checkout = await OpenAsync();
        First.Script(GatewayOperations.ConfirmCard,
            GatewayResult<CardConfirmation>.Unavailable("down", outcomeUnknown: false));
        var failed = await EnterAndPayAsync(checkout);

        // When
        var entry = await Entry(checkout);
        var paid = await Pay(checkout);

        // Then
        Assert.Equal([CheckoutPageMessages.CardAccountFailed], failed.Errors);
        Assert.Equal("second", entry.Data!.CardEntry!.Company);
        Assert.Equal([CheckoutPageMessages.Paid], paid.Messages);
        Assert.Equal([_first.Id], checkout.FailedAccountIds);
        Assert.Equal((PaymentState.Failed, PaymentFailureKind.CompanyFailure),
            (PaymentAt(_first).State, PaymentAt(_first).FailureKind));
        Assert.Equal(PaymentState.Succeeded, PaymentAt(_second).State);
        Assert.Equal(_second, checkout.Subscription!.DefaultMethod!.PaymentAccount);
    }

    [UnitTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task GivenTheFirstAccountCannotShowItsFields_WhenTheCustomerAsksForThem_ThenTheNextAccountShowsThem(
        bool broken)
    {
        // Given
        var checkout = await OpenAsync();

        if (broken)
        {
            _gateways.Broken.Add(_first.Id);
        }
        else
        {
            First.Script(GatewayOperations.PrepareCardEntry, GatewayResult<CardEntry>.Unavailable("down"));
        }

        // When
        var entry = await Entry(checkout);

        // Then
        Assert.Equal("second", entry.Data!.CardEntry!.Company);
        Assert.Equal(_second, checkout.PaymentAccount);
        Assert.Equal([_first.Id], checkout.FailedAccountIds);
    }

    [UnitFact]
    public async Task GivenEveryAccountFailed_WhenTheCustomerAsksForTheCardFields_ThenCardPaymentIsUnavailable()
    {
        // Given
        var checkout = await OpenAsync();
        _gateways.Broken.Add(_first.Id);
        Second.Script(GatewayOperations.PrepareCardEntry, GatewayResult<CardEntry>.Unavailable("down"));

        // When
        var entry = await Entry(checkout);
        var again = await Entry(checkout);

        // Then (AF-07)
        Assert.Equal([CheckoutPageMessages.CardUnavailable], entry.Errors);
        Assert.Equal([CheckoutPageMessages.CardUnavailable], again.Errors);
        Assert.Equal([_first.Id, _second.Id], checkout.FailedAccountIds);
        Assert.Null(checkout.AttemptKey);
    }

    [UnitFact]
    public async Task GivenTheAccountsGatewayIsGoneWhenThePaymentStarts_WhenTheCustomerPays_ThenTheNextAccountIsUsed()
    {
        // Given
        var checkout = await OpenAsync();
        await Entry(checkout);
        _gateways.Broken.Add(_first.Id);

        // When
        var failed = await Pay(checkout);
        var entry = await Entry(checkout);

        // Then
        Assert.Equal([CheckoutPageMessages.CardAccountFailed], failed.Errors);
        Assert.Equal("second", entry.Data!.CardEntry!.Company);
        Assert.Empty(_payments.Query());
    }

    [UnitTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GivenADecline_WhenTheCustomerTriesAgain_ThenTheSameAccountTakesTheCard(bool currencyMismatch)
    {
        // Given
        var checkout = await OpenAsync();

        if (currencyMismatch)
        {
            First.Script(GatewayOperations.ConfirmCard,
                GatewayResult<CardConfirmation>.Declined(GatewayErrorCodes.CardCurrencyMismatch));
        }
        else
        {
            First.Script(GatewayOperations.ConfirmCard, GatewayResult<CardConfirmation>.Declined("card_declined"));
        }

        await EnterAndPayAsync(checkout);

        // When
        var entry = await Entry(checkout);

        // Then (AF-08, AF-15, FR-GW-15: never another account)
        Assert.Equal("first", entry.Data!.CardEntry!.Company);
        Assert.Empty(checkout.FailedAccountIds);
    }

    [UnitFact]
    public async Task GivenATrialCardSaveWhoseOutcomeIsUnknown_WhenTheCustomerTriesAgain_ThenTheSameAccountTakesIt()
    {
        // Given
        var checkout = await OpenAsync(trial: 14);
        First.Script(GatewayOperations.ConfirmCard,
            GatewayResult<CardConfirmation>.Unavailable("timeout", outcomeUnknown: true));
        var failed = await EnterAndPayAsync(checkout);

        // When
        var entry = await Entry(checkout);

        // Then (FR-GW-16: a card saved with its outcome unknown is tried nowhere else)
        Assert.Equal([CheckoutPageMessages.CardAccountFailed], failed.Errors);
        Assert.Equal(("first", "Save"), (entry.Data!.CardEntry!.Company, entry.Data.CardEntry.Mode));
        Assert.Empty(checkout.FailedAccountIds);
    }

    // AF-16: unknown outcomes (FR-GW-16).

    [UnitFact]
    public async Task GivenAnUnknownOutcomeTheCompanyNeverTook_WhenTheSearchDelayPasses_ThenTheNextAccountIsUsed()
    {
        // Given
        var checkout = await OpenAsync();
        First.Script(GatewayOperations.ConfirmCard,
            GatewayResult<CardConfirmation>.Unavailable("timeout", outcomeUnknown: true));
        var waiting = await EnterAndPayAsync(checkout);
        var refused = await Entry(checkout);

        // When
        await Settle();
        var early = checkout.State;
        _clock.Advance(SettlePaymentsJob.SearchDelay);
        await Settle();
        var entry = await Entry(checkout);

        // Then
        Assert.Equal([CheckoutPageMessages.Processing], waiting.Messages);
        Assert.Equal([CheckoutPageMessages.NotPayable], refused.Errors);
        Assert.Equal(CheckoutState.Processing, early);
        Assert.Equal((PaymentState.Failed, PaymentFailureKind.CompanyFailure),
            (PaymentAt(_first).State, PaymentAt(_first).FailureKind));
        Assert.Equal("second", entry.Data!.CardEntry!.Company);
        Assert.Contains(First.Calls, call => call.Operation == GatewayOperations.FindPayment &&
                                             (string)call.Request! == PaymentAt(_first).PublicId.ToString());
    }

    [UnitFact]
    public async Task GivenAnUnknownOutcomeTheCompanyCharged_WhenTheSearchDelayPasses_ThenThePlanStarts()
    {
        // Given
        var checkout = await OpenAsync();
        First.ScriptActedButUnknown(GatewayOperations.ConfirmCard);
        await EnterAndPayAsync(checkout);

        // When
        _clock.Advance(SettlePaymentsJob.SearchDelay);
        await Settle();

        // Then: the card saved with it is not known, so the subscription has no default method yet
        Assert.Equal(CheckoutState.Paid, checkout.State);
        Assert.Equal((SubscriptionState.Active, null), (checkout.Subscription!.State, checkout.Subscription.DefaultMethod));
        Assert.Equal(PaymentState.Succeeded, PaymentAt(_first).State);
        Assert.NotNull(PaymentAt(_first).CompanyReference);
        Assert.Equal([EventTypes.CheckoutPaid, EventTypes.SubscriptionCreated], _events.Types);
    }

    [UnitTheory]
    [InlineData(GatewayPaymentStates.Failed, CheckoutState.Failed)]
    [InlineData(GatewayPaymentStates.NeedsCustomer, CheckoutState.Failed)]
    [InlineData(GatewayPaymentStates.Pending, CheckoutState.Processing)]
    public async Task GivenAnUnknownOutcome_WhenThePaymentFoundIsNotPaid_ThenItSettlesByItsState(
        GatewayPaymentStates found, CheckoutState state)
    {
        // Given
        var checkout = await OpenAsync();
        First.Script(GatewayOperations.ConfirmCard,
            GatewayResult<CardConfirmation>.Unavailable("timeout", outcomeUnknown: true));
        await EnterAndPayAsync(checkout);
        First.Script(GatewayOperations.FindPayment, GatewayResult<GatewayPayment>.Succeeded(new GatewayPayment
        {
            PaymentId = "pay_found",
            Amount = new Money(1000, "BRL"),
            State = found
        }));

        // When
        _clock.Advance(SettlePaymentsJob.SearchDelay);
        await Settle();

        // Then
        Assert.Equal(state, checkout.State);
        Assert.Equal("pay_found", PaymentAt(_first).CompanyReference);
        Assert.Empty(checkout.FailedAccountIds);
        Assert.Equal(state == CheckoutState.Failed ? [EventTypes.CheckoutFailed] : [], _events.Types);
    }

    [UnitFact]
    public async Task GivenAnUnknownOutcome_WhenTheCompanyCannotBeSearched_ThenTheCheckoutKeepsWaiting()
    {
        // Given
        var checkout = await OpenAsync();
        First.Script(GatewayOperations.ConfirmCard,
            GatewayResult<CardConfirmation>.Unavailable("timeout", outcomeUnknown: true));
        await EnterAndPayAsync(checkout);
        First.Script(GatewayOperations.FindPayment, GatewayResult<GatewayPayment>.Unavailable("down"));

        // When
        _clock.Advance(SettlePaymentsJob.SearchDelay);
        await Settle();

        // Then
        Assert.Equal(CheckoutState.Processing, checkout.State);
        Assert.Equal(PaymentState.Pending, PaymentAt(_first).State);
    }

    // Notifications (FR-GW-07 – FR-GW-13, FR-GW-17).

    [UnitTheory]
    [InlineData(true, CheckoutState.Paid)]
    [InlineData(false, CheckoutState.Failed)]
    public async Task GivenThe3DSecureStep_WhenTheCompanysPaymentNotificationArrives_ThenTheCheckoutSettlesOnce(
        bool succeeded, CheckoutState state)
    {
        // Given
        var checkout = await OpenAsync();
        First.Script(GatewayOperations.ConfirmCard, GatewayResult<CardConfirmation>.NeedsCustomer("pi_secret"));
        await EnterAndPayAsync(checkout);
        First.CompleteCustomerStep(checkout.ConfirmationId!, succeeded);
        var payment = PaymentAt(_first);
        var notification = First.Notify(
            succeeded ? GatewayEventTypes.PaymentSucceeded : GatewayEventTypes.PaymentFailed,
            payment.CompanyReference!, payment.PublicId.ToString(), _clock.GetUtcNow());

        // When
        var applied = await Receive(_first, notification);
        var repeated = await Receive(_first, notification);

        // Then
        Assert.Equal([NotificationMessages.Applied], applied.Messages);
        Assert.Equal([NotificationMessages.Applied], repeated.Messages);
        Assert.Equal(state, checkout.State);
        Assert.Equal(succeeded ? [EventTypes.CheckoutPaid, EventTypes.SubscriptionCreated] : [EventTypes.CheckoutFailed],
            _events.Types);
        Assert.Equal(1, First.Calls.Count(call => call.Operation == GatewayOperations.GetCardConfirmation));
        var stored = Assert.Single(_notifications.Query());
        Assert.Equal((_first, (DateTimeOffset?)_clock.GetUtcNow()), (stored.PaymentAccount, stored.AppliedAt));
    }

    [UnitFact]
    public async Task GivenAnAppliedEvent_WhenTheCompanySendsItAgain_ThenItIsNotAppliedAgain()
    {
        // Given: the customer is still at their bank's step
        var checkout = await OpenAsync();
        First.Script(GatewayOperations.ConfirmCard, GatewayResult<CardConfirmation>.NeedsCustomer("pi_secret"));
        await EnterAndPayAsync(checkout);
        var payment = PaymentAt(_first);
        var notification = First.Notify(GatewayEventTypes.PaymentNeedsCustomer, payment.CompanyReference!,
            payment.PublicId.ToString(), _clock.GetUtcNow());
        await Receive(_first, notification);

        // When
        var repeated = await Receive(_first, notification);

        // Then (FR-GW-13: read back once, by the first)
        Assert.Equal([NotificationMessages.Applied], repeated.Messages);
        Assert.Equal(1, First.Calls.Count(call => call.Operation == GatewayOperations.GetCardConfirmation));
        Assert.Equal(CheckoutState.Processing, checkout.State);
    }

    [UnitFact]
    public async Task GivenATrialCardSaveWaitingForTheCustomer_WhenMethodSavedArrives_ThenTheTrialStarts()
    {
        // Given
        var checkout = await OpenAsync(trial: 14);
        First.Script(GatewayOperations.ConfirmCard, GatewayResult<CardConfirmation>.NeedsCustomer("seti_secret"));
        await EnterAndPayAsync(checkout);
        var confirmationId = checkout.ConfirmationId!;
        First.CompleteCustomerStep(confirmationId, true);

        // When
        var applied = await Receive(_first,
            First.Notify(GatewayEventTypes.MethodSaved, confirmationId, checkout.PublicId.ToString(),
                _clock.GetUtcNow()));

        // Then
        Assert.Equal([NotificationMessages.Applied], applied.Messages);
        Assert.Equal((CheckoutState.Paid, SubscriptionState.Trialing),
            (checkout.State, checkout.Subscription!.State));
        Assert.NotNull(checkout.Subscription.DefaultMethod);
    }

    [UnitFact]
    public async Task GivenAnUnknownOutcome_WhenTheCompanysPaymentNotificationArrives_ThenItSettlesTheCheckout()
    {
        // Given
        var checkout = await OpenAsync();
        First.Script(GatewayOperations.ConfirmCard,
            GatewayResult<CardConfirmation>.Unavailable("timeout", outcomeUnknown: true));
        await EnterAndPayAsync(checkout);
        var payment = PaymentAt(_first);

        // When
        var applied = await Receive(_first,
            First.Notify(GatewayEventTypes.PaymentSucceeded, "pay_late", payment.PublicId.ToString(),
                _clock.GetUtcNow()));

        // Then
        Assert.Equal([NotificationMessages.Applied], applied.Messages);
        Assert.Equal(CheckoutState.Paid, checkout.State);
        Assert.Equal((PaymentState.Succeeded, "pay_late"), (payment.State, payment.CompanyReference));
    }

    [UnitFact]
    public async Task GivenACompanyThatCannotBeReadBack_WhenTheNotificationArrives_ThenItIsAskedForAgainUntilApplied()
    {
        // Given
        var checkout = await OpenAsync();
        First.Script(GatewayOperations.ConfirmCard, GatewayResult<CardConfirmation>.NeedsCustomer("pi_secret"));
        await EnterAndPayAsync(checkout);
        First.CompleteCustomerStep(checkout.ConfirmationId!, true);
        var payment = PaymentAt(_first);
        var notification = First.Notify(GatewayEventTypes.PaymentSucceeded, payment.CompanyReference!,
            payment.PublicId.ToString(), _clock.GetUtcNow());
        First.Script(GatewayOperations.GetCardConfirmation, GatewayResult<CardConfirmation>.Unavailable("down"));

        // When
        var later = await Receive(_first, notification);
        var pending = _notifications.Query().Single().AppliedAt;
        var applied = await Receive(_first, notification);

        // Then
        Assert.Equal([NotificationMessages.Unavailable], later.Errors);
        Assert.Null(pending);
        Assert.Equal([NotificationMessages.Applied], applied.Messages);
        Assert.Equal(CheckoutState.Paid, checkout.State);
        Assert.NotNull(Assert.Single(_notifications.Query()).AppliedAt);
    }

    [UnitFact]
    public async Task GivenAnEventAboutNothingWaiting_WhenItArrives_ThenItIsAppliedWithoutChangingAnything()
    {
        // Given
        var notification = First.Notify(GatewayEventTypes.PaymentSucceeded, "pay_unknown", null, _clock.GetUtcNow());

        // When
        var applied = await Receive(_first, notification);

        // Then
        Assert.Equal([NotificationMessages.Applied], applied.Messages);
        Assert.NotNull(Assert.Single(_notifications.Query()).AppliedAt);
        Assert.Empty(_events.Types);
    }

    [UnitFact]
    public async Task GivenAKindNoUseCaseAppliesYet_WhenItArrives_ThenItIsKeptUnapplied()
    {
        // Given
        var notification = First.Notify(GatewayEventTypes.RefundSucceeded, "re_1", null, _clock.GetUtcNow());

        // When
        var output = await Receive(_first, notification);

        // Then
        Assert.Equal([NotificationMessages.Ignored], output.Messages);
        Assert.Null(Assert.Single(_notifications.Query()).AppliedAt);
    }

    [UnitFact]
    public async Task GivenAnUnverifiableNotification_WhenItArrives_ThenNothingChanges()
    {
        // Given
        var checkout = await OpenAsync();
        First.Script(GatewayOperations.ConfirmCard, GatewayResult<CardConfirmation>.NeedsCustomer("pi_secret"));
        await EnterAndPayAsync(checkout);
        First.CompleteCustomerStep(checkout.ConfirmationId!, true);
        var payment = PaymentAt(_first);
        var signed = First.Notify(GatewayEventTypes.PaymentSucceeded, payment.CompanyReference!, null,
            _clock.GetUtcNow());

        // When: another account's secret, a stale signature, and a forged body
        var otherAccount = await Receive(_second, Second.Notify(GatewayEventTypes.PaymentSucceeded,
            payment.CompanyReference!, null, _clock.GetUtcNow()) with
        { Headers = signed.Headers });
        _clock.Advance(TimeSpan.FromMinutes(10));
        var stale = await Receive(_first, signed);
        var forged = await Receive(_first, signed with { Body = signed.Body.Replace("pay_", "pay_x") });

        // Then (AF-09, FR-GW-12)
        Assert.Equal([NotificationMessages.Refused], otherAccount.Errors);
        Assert.Equal([NotificationMessages.Refused], stale.Errors);
        Assert.Equal([NotificationMessages.Refused], forged.Errors);
        Assert.Equal(CheckoutState.Processing, checkout.State);
        Assert.Empty(_notifications.Query());
    }

    [UnitTheory]
    [InlineData(false, "first")]
    [InlineData(true, "other")]
    public async Task GivenAnAddressNoAccountHas_WhenANotificationArrives_ThenItIsNotFound(bool knownAccount,
        string company)
    {
        // Given
        var account = knownAccount
            ? _first
            : PaymentAccount.Connect(_seller, "first", "creds", 1, new Dictionary<string, string>(),
                [PaymentMethodKind.Card], ["BRL"], _person, _clock.GetUtcNow());

        // When
        var output = await Receive(account,
            First.Notify(GatewayEventTypes.PaymentSucceeded, "pay_1", null, _clock.GetUtcNow()), company);

        // Then
        Assert.Equal([NotificationMessages.AccountNotFound], output.Errors);
    }

    [UnitFact]
    public async Task GivenAnAccountWhoseGatewayIsGone_WhenANotificationArrives_ThenItIsAskedForAgain()
    {
        // Given
        _gateways.Broken.Add(_first.Id);

        // When
        var output = await Receive(_first,
            First.Notify(GatewayEventTypes.PaymentSucceeded, "pay_1", null, _clock.GetUtcNow()));

        // Then
        Assert.Equal([NotificationMessages.Unavailable], output.Errors);
    }

    [UnitFact]
    public async Task GivenAVerifiedNotificationOfAnUnknownKind_WhenItArrives_ThenItIsIgnoredAndNotKept()
    {
        // Given
        var notification = First.SignedBody(
            """{"id":"evt_1","type":"customer.created","object_id":"cus_1","occurred_at":1700000000}""",
            _clock.GetUtcNow());

        // When
        var output = await Receive(_first, notification);

        // Then
        Assert.Equal([NotificationMessages.Ignored], output.Messages);
        Assert.Empty(_notifications.Query());
    }
}
