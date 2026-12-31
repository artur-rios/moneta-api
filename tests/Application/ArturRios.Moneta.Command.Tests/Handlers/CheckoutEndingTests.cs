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

/// <summary>UC-25: a checkout expires or is canceled, and a payment confirmed after it ended is owed back.</summary>
public class CheckoutEndingTests
{
    private const string EntryToken = "tok_visa";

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
    private readonly AsyncFakeRepository<Integration, long> _integrations = new();
    private readonly AccountGateways _gateways = new();
    private readonly RecordingEvents _events = new();
    private readonly Guid _person = Guid.NewGuid();
    private readonly Seller _seller;
    private readonly Integration _integration;
    private readonly PaymentAccount _account;

    public CheckoutEndingTests()
    {
        _seller = Seller.Create("Alpha", "BR", _clock.GetUtcNow().AddDays(-30));
        _integration = Integration.Create(_seller, "App", _person, _clock.GetUtcNow());
        _integrations.CreateAsync(_integration).GetAwaiter().GetResult();
        _account = PaymentAccount.Connect(_seller, "first", "creds", 1, new Dictionary<string, string>(),
            [PaymentMethodKind.Card], ["BRL", "USD"], _person, _clock.GetUtcNow());
        _accounts.CreateAsync(_account).GetAwaiter().GetResult();
        _orders.CreateAsync(new PaymentOrderEntry
        {
            Method = PaymentMethodKind.Card,
            Currency = "BRL",
            PaymentAccount = _account,
            Position = 1
        }).GetAwaiter().GetResult();
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private FakePaymentGateway Gateway => _gateways.For(_account);

    private CheckoutPages Pages() => new(_checkouts, _orders, new AsyncFakeRepository<ManualPix, long>(), _customers, _clock);

    private CheckoutPayments Payments() => new(Pages(), _checkouts, _customers, _methods, _subscriptions, _bills,
        _payments, _gateways, _events, new TestLinks(), new TestTransactions(), _clock);

    private ManualPixPayments ManualPix() =>
        new(Pages(), Payments(), _payments, _checkouts, new TestTransactions(), _clock);

    private Renewals Renewals() => new(_subscriptions, _bills, _payments, new AsyncFakeRepository<OutgoingEmail, long>(),
        _gateways, _events, new RecordingOutbox(), new TestLinks(), new TestTransactions(), _clock,
        new SubscriptionChanges(_subscriptions, _bills, _payments, new AsyncFakeRepository<Price, long>(),
            new AsyncFakeRepository<Coupon, long>(), _gateways, _events, new TestTransactions(), _clock));

    private CheckoutEndings Endings() => new(_checkouts, _events, new TestLinks(), new TestTransactions());

    private async Task<Checkout> OpenAsync(Integration? integration = null, int? trial = null)
    {
        var owner = integration ?? _integration;
        var product = Product.Create(owner.Seller, "Pro", "The pro plan", ProductKind.Plan, _person,
            _clock.GetUtcNow());
        var price = Price.Create(product, new PriceTerms(1000, 300, PriceInterval.Monthly, trial, false), _person,
            _clock.GetUtcNow());
        var checkout = Checkout.Open(owner,
            new CheckoutTerms(price, 1, null, null, "ada@example.com", "user-42", new Dictionary<string, string>(),
                "https://app.example.com/ok", "https://app.example.com/back", _clock.GetUtcNow().AddHours(2)),
            _clock.GetUtcNow());
        checkout.SetCustomerDetails("ada@example.com", "Ada", "BR", null);
        await _checkouts.CreateAsync(checkout, Ct);

        return checkout;
    }

    /// <summary>The customer enters a card and their bank asks for its own step (3-D Secure).</summary>
    private async Task<Checkout> WaitingOnTheBankAsync(int? trial = null)
    {
        var checkout = await OpenAsync(trial: trial);
        Gateway.Script(GatewayOperations.ConfirmCard,
            GatewayResult<CardConfirmation>.NeedsCustomer(trial is null ? "pi_secret" : "seti_secret"));
        var entry = await new PrepareCardEntryCommandHandler(Pages(), Payments(), _gateways)
            .HandleAsync(new PrepareCardEntryCommand { CheckoutId = checkout.PublicId }, Ct);
        Assert.True(entry.Success, string.Join(", ", entry.Errors));
        var paid = await new PayCheckoutCommandHandler(Pages(), Payments(), ManualPix())
            .HandleAsync(new PayCheckoutCommand { CheckoutId = checkout.PublicId, EntryToken = EntryToken }, Ct);
        Assert.Equal([CheckoutPageMessages.NeedsCustomer], paid.Messages);
        _events.Recorded.Clear();

        return checkout;
    }

    private Task Expire() =>
        new ExpireCheckoutsJob(Pages(), Endings(), _clock, NullLogger<ExpireCheckoutsJob>.Instance).RunAsync(Ct);

    private Task<DataOutput<CheckoutCommandOutput?>> Cancel(Guid checkoutId, Guid? integrationId = null) =>
        new CancelCheckoutCommandHandler(new AppAccess(_integrations), Pages(), Endings(), _clock)
            .HandleAsync(new CancelCheckoutCommand
            {
                IntegrationId = integrationId ?? _integration.PublicId,
                CheckoutId = checkoutId
            }, Ct);

    private Task<DataOutput<NotificationCommandOutput?>> Receive(GatewayNotification notification) =>
        new ReceiveNotificationCommandHandler(_accounts, _notifications, _gateways, Payments(), Renewals(), TestSetups.None(_gateways, _clock), TestSetups.NoRemovals(_gateways, _clock),
                TestSetups.NoUpdates(_gateways, _clock), TestSetups.NoRefunds(_gateways, _clock),
                TestSetups.NoDisputes(_clock), _clock,
                NullLogger<ReceiveNotificationCommandHandler>.Instance)
            .HandleAsync(new ReceiveNotificationCommand
            {
                Company = _account.Company,
                AccountId = _account.PublicId,
                Headers = notification.Headers,
                Body = notification.Body
            }, Ct);

    // Expiry (FR-CK-28).

    [UnitTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GivenAnUnpaidCheckoutPastItsExpiry_WhenTheSchedulerRuns_ThenItExpiresAndTheAppIsTold(
        bool failed)
    {
        // Given
        var checkout = await OpenAsync();

        if (failed)
        {
            checkout.Fail("card_declined");
        }

        _clock.Advance(TimeSpan.FromHours(2));

        // When (steps 1 to 3)
        await Expire();
        await Expire();

        // Then
        Assert.Equal(CheckoutState.Expired, checkout.State);
        var (type, data) = Assert.Single(_events.Recorded);
        Assert.Equal(EventTypes.CheckoutExpired, type);
        Assert.Equal((checkout.PublicId, CheckoutState.Expired),
            (((AppCheckoutView)data).Id, ((AppCheckoutView)data).State));
    }

    [UnitFact]
    public async Task GivenACheckoutWaitingOnTheCustomersBank_WhenItsExpiryPasses_ThenItExpiresAndItsBillIsVoid()
    {
        // Given
        var checkout = await WaitingOnTheBankAsync();
        _clock.Advance(TimeSpan.FromHours(2));

        // When
        await Expire();

        // Then
        Assert.Equal((CheckoutState.Expired, BillState.Void), (checkout.State, checkout.Bill!.State));
        Assert.Equal([EventTypes.CheckoutExpired], _events.Types);
        Assert.Equal(PaymentState.Pending, Assert.Single(_payments.Query()).State);
    }

    [UnitFact]
    public async Task GivenCheckoutsNotDueToExpire_WhenTheSchedulerRuns_ThenNoneChanges()
    {
        // Given: one still in time, one paid, and one whose outcome the company left unknown (AF-16)
        var inTime = await OpenAsync();
        var paid = await OpenAsync();
        paid.Paid(null, null);
        var unknown = await OpenAsync();
        unknown.Process();
        _clock.Advance(TimeSpan.FromHours(2) - TimeSpan.FromSeconds(1));
        var later = await OpenAsync();
        _clock.Advance(TimeSpan.FromSeconds(1));

        // When
        await Expire();

        // Then
        Assert.Equal([CheckoutState.Expired, CheckoutState.Paid, CheckoutState.Processing, CheckoutState.Open],
            [inTime.State, paid.State, unknown.State, later.State]);
    }

    [UnitFact]
    public async Task GivenMoreDueCheckoutsThanABatch_WhenTheSchedulerRuns_ThenItExpiresOneBatchAPass()
    {
        // Given
        for (var i = 0; i <= ExpireCheckoutsJob.BatchSize; i++)
        {
            await OpenAsync();
        }

        _clock.Advance(TimeSpan.FromHours(3));

        // When
        await Expire();
        var first = _checkouts.Query().Count(x => x.State == CheckoutState.Expired);
        await Expire();

        // Then
        Assert.Equal(ExpireCheckoutsJob.BatchSize, first);
        Assert.All(_checkouts.Query(), x => Assert.Equal(CheckoutState.Expired, x.State));
    }

    // Cancellation by the app (FR-CK-29).

    [UnitFact]
    public async Task GivenAnOpenCheckout_WhenTheAppCancelsIt_ThenItIsCanceledAndTheAppIsTold()
    {
        // Given
        var checkout = await OpenAsync();

        // When (steps 1 to 4)
        var output = await Cancel(checkout.PublicId);

        // Then
        Assert.True(output.Success, string.Join(", ", output.Errors));
        Assert.Equal([CheckoutMessages.Canceled], output.Messages);
        Assert.Equal((checkout.PublicId, CheckoutState.Canceled),
            (output.Data!.Checkout!.Id, output.Data.Checkout.State));
        Assert.Equal(CheckoutState.Canceled, checkout.State);
        Assert.Equal([EventTypes.CheckoutCanceled], _events.Types);
    }

    [UnitFact]
    public async Task GivenACheckoutWaitingOnTheCustomersBank_WhenTheAppCancelsIt_ThenItIsCanceled()
    {
        // Given
        var checkout = await WaitingOnTheBankAsync();

        // When
        var output = await Cancel(checkout.PublicId);

        // Then
        Assert.Equal([CheckoutMessages.Canceled], output.Messages);
        Assert.Equal((CheckoutState.Canceled, BillState.Void), (checkout.State, checkout.Bill!.State));
    }

    [UnitFact]
    public async Task GivenAnUnknownKey_WhenTheAppCancels_ThenItIsRefused()
    {
        // Given (AF-01)
        var checkout = await OpenAsync();

        // When
        var output = await Cancel(checkout.PublicId, Guid.NewGuid());

        // Then
        Assert.Equal([AppMessages.KeyRefused], output.Errors);
        Assert.Equal(CheckoutState.Open, checkout.State);
    }

    [UnitTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task GivenAnotherSellersOrNoCheckout_WhenTheAppCancelsIt_ThenItIsNotFound(bool otherSeller)
    {
        // Given (AF-02)
        var other = Integration.Create(Seller.Create("Beta", "BR", _clock.GetUtcNow()), "App", _person,
            _clock.GetUtcNow());
        var checkout = await OpenAsync(other);

        // When
        var output = await Cancel(otherSeller ? checkout.PublicId : Guid.NewGuid());

        // Then
        Assert.Equal([CheckoutMessages.CheckoutNotFound], output.Errors);
        Assert.Equal(CheckoutState.Open, checkout.State);
        Assert.Empty(_events.Recorded);
    }

    [UnitTheory]
    [InlineData("Paid")]
    [InlineData("Expired")]
    [InlineData("Canceled")]
    [InlineData("PastItsExpiry")]
    [InlineData("OutcomeUnknown")]
    public async Task GivenACheckoutNoLongerOpen_WhenTheAppCancelsIt_ThenItIsAConflictAndNothingChanges(
        string state)
    {
        // Given (AF-03)
        var checkout = await OpenAsync();

        switch (state)
        {
            case "Paid":
                checkout.Paid(null, null);
                break;
            case "Expired":
                checkout.Expire();
                break;
            case "Canceled":
                checkout.Cancel();
                break;
            case "PastItsExpiry":
                _clock.Advance(TimeSpan.FromHours(2));
                break;
            case "OutcomeUnknown":
                checkout.Process();
                break;
        }

        var before = checkout.State;

        // When
        var output = await Cancel(checkout.PublicId);

        // Then
        Assert.Equal([CheckoutMessages.NotOpen], output.Errors);
        Assert.Equal(before, checkout.State);
        Assert.Empty(_events.Recorded);
    }

    // AF-06: a payment confirmed after the checkout ended (FR-CK-30).

    [UnitTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task GivenAnEndedCheckout_WhenTheCompanyConfirmsItsPaymentLate_ThenThePaymentIsOwedBack(bool expired)
    {
        // Given
        var checkout = await WaitingOnTheBankAsync();

        if (expired)
        {
            _clock.Advance(TimeSpan.FromHours(2));
            await Expire();
        }
        else
        {
            await Cancel(checkout.PublicId);
        }

        _events.Recorded.Clear();
        var payment = Assert.Single(_payments.Query());
        _clock.Advance(TimeSpan.FromMinutes(5));
        var reference = payment.CompanyReference ?? "pi_late";
        var notification = Gateway.Notify(GatewayEventTypes.PaymentSucceeded, reference,
            payment.PublicId.ToString(), _clock.GetUtcNow());

        // When
        var applied = await Receive(notification);
        var repeated = await Receive(notification);

        // Then: the refund itself is made by UC-34's automatic refunds
        Assert.Equal([NotificationMessages.Applied], applied.Messages);
        Assert.Equal([NotificationMessages.Applied], repeated.Messages);
        Assert.Equal(expired ? CheckoutState.Expired : CheckoutState.Canceled, checkout.State);
        Assert.Equal((PaymentState.Succeeded, reference, _clock.GetUtcNow()),
            (payment.State, payment.CompanyReference, payment.RefundDueAt!.Value));
        Assert.Equal(BillState.Void, checkout.Bill!.State);
        Assert.Null(checkout.Subscription);
        Assert.Empty(_events.Recorded);
        Assert.DoesNotContain(Gateway.Calls, call => call.Operation == GatewayOperations.GetCardConfirmation);
    }

    [UnitFact]
    public async Task GivenAnEndedCheckout_WhenTheCompanyReportsItsPaymentFailed_ThenThePaymentFailsAndNothingIsOwed()
    {
        // Given
        var checkout = await WaitingOnTheBankAsync();
        await Cancel(checkout.PublicId);
        var payment = Assert.Single(_payments.Query());

        // When
        var applied = await Receive(Gateway.Notify(GatewayEventTypes.PaymentFailed, "pi_late",
            payment.PublicId.ToString(), _clock.GetUtcNow()));

        // Then
        Assert.Equal([NotificationMessages.Applied], applied.Messages);
        Assert.Equal((PaymentState.Failed, PaymentFailureKind.Decline, null),
            (payment.State, payment.FailureKind, payment.RefundDueAt));
        Assert.Equal(CheckoutState.Canceled, checkout.State);
    }

    [UnitFact]
    public async Task GivenAnEndedCheckout_WhenTheCompanySaysItsPaymentStillNeedsTheCustomer_ThenNothingChanges()
    {
        // Given
        var checkout = await WaitingOnTheBankAsync();
        await Cancel(checkout.PublicId);
        var payment = Assert.Single(_payments.Query());

        // When
        var applied = await Receive(Gateway.Notify(GatewayEventTypes.PaymentNeedsCustomer, "pi_late",
            payment.PublicId.ToString(), _clock.GetUtcNow()));

        // Then
        Assert.Equal([NotificationMessages.Applied], applied.Messages);
        Assert.Equal(PaymentState.Pending, payment.State);
    }

    [UnitFact]
    public async Task GivenAnEndedTrialCheckout_WhenTheCompanySavesItsCardLate_ThenNothingStarts()
    {
        // Given: a trial saves the card without a charge, so nothing is owed
        var checkout = await WaitingOnTheBankAsync(trial: 7);
        var confirmationId = checkout.ConfirmationId!;
        await Cancel(checkout.PublicId);
        _events.Recorded.Clear();

        // When
        var applied = await Receive(Gateway.Notify(GatewayEventTypes.MethodSaved, confirmationId,
            checkout.PublicId.ToString(), _clock.GetUtcNow()));

        // Then
        Assert.Equal([NotificationMessages.Applied], applied.Messages);
        Assert.Equal(CheckoutState.Canceled, checkout.State);
        Assert.Empty(_subscriptions.Query());
        Assert.Empty(_events.Recorded);
    }
}
