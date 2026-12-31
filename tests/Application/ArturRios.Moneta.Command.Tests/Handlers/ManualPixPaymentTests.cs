using ArturRios.Moneta.Command.Handlers;
using ArturRios.Moneta.Command.Input;
using ArturRios.Moneta.Command.Jobs;
using ArturRios.Moneta.Command.Output;
using ArturRios.Moneta.Command.Tests.Support;
using ArturRios.Moneta.Domain;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Shared.Apps;
using ArturRios.Moneta.Shared.Checkouts;
using ArturRios.Moneta.Shared.Data;
using ArturRios.Moneta.Shared.Messages;
using ArturRios.Moneta.Shared.Sellers;
using ArturRios.Output;
using ArturRios.Util.Test.Attributes;
using ArturRios.Util.Test.Mock;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace ArturRios.Moneta.Command.Tests.Handlers;

/// <summary>UC-24: a customer pays a checkout by manual Pix, and an Owner or Admin confirms or rejects the payment.</summary>
public class ManualPixPaymentTests
{
    private const string PixKey = "52998224725";

    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 12, 31, 12, 0, 0, TimeSpan.Zero));
    private readonly AsyncFakeRepository<Checkout, long> _checkouts = new();
    private readonly AsyncFakeRepository<PaymentOrderEntry, long> _orders = new();
    private readonly AsyncFakeRepository<ManualPix, long> _manualPixes = new();
    private readonly AsyncFakeRepository<Customer, long> _customers = new();
    private readonly AsyncFakeRepository<PaymentMethod, long> _methods = new();
    private readonly AsyncFakeRepository<Subscription, long> _subscriptions = new();
    private readonly AsyncFakeRepository<Bill, long> _bills = new();
    private readonly AsyncFakeRepository<Payment, long> _payments = new();
    private readonly AsyncFakeRepository<Refund, long> _refunds = new();
    private readonly AsyncFakeRepository<Member, long> _members = new();
    private readonly AsyncFakeRepository<Integration, long> _integrations = new();
    private readonly AccountGateways _gateways = new();
    private readonly RecordingEvents _events = new();
    private readonly Guid _owner = Guid.NewGuid();
    private readonly Seller _seller;
    private readonly Integration _integration;
    private ITransactions _transactions = new TestTransactions();

    public ManualPixPaymentTests()
    {
        _seller = Seller.Create("Alpha", "BR", _clock.GetUtcNow().AddDays(-30));
        _integration = Integration.Create(_seller, "App", _owner, _clock.GetUtcNow());
        _integrations.CreateAsync(_integration).GetAwaiter().GetResult();
        _members.CreateAsync(Member.Create(_seller, _owner, "Olga", "olga@example.com", MemberRole.Owner,
            _clock.GetUtcNow())).GetAwaiter().GetResult();
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private CheckoutPages Pages() => new(_checkouts, _orders, _manualPixes, _customers, _clock);

    private CheckoutPayments Payments() => new(Pages(), _checkouts, _customers, _methods, _subscriptions, _bills,
        _payments, _gateways, _events, new TestLinks(), _transactions, _clock);

    private ManualPixPayments ManualPix() => new(Pages(), Payments(), _payments, _checkouts, _transactions, _clock);

    private SellerAccess Access() => new(_members, new AsyncFakeRepository<FormerMember, long>());

    private CheckoutEndings Endings() => new(_checkouts, _events, new TestLinks(), new TestTransactions());

    private Refunds Refunds() => new(_payments, _refunds, new AsyncFakeRepository<OutgoingEmail, long>(),
        new RecordingOutbox(), _gateways, _events, new TestTransactions(), _clock);

    /// <summary>The seller's Owner turns manual Pix on, as UC-11 does.</summary>
    private async Task<ManualPix> TurnOnAsync(string name = "José Conceição", string city = "São Paulo")
    {
        var manualPix = Domain.Entities.ManualPix.TurnOnFor(_seller, PixKey, name, city, _owner, _clock.GetUtcNow());
        await _manualPixes.CreateAsync(manualPix, Ct);
        _seller.Changes.Clear();

        return manualPix;
    }

    private async Task<Guid> MemberAsync(MemberRole role, Seller? seller = null)
    {
        var identity = Guid.NewGuid();
        await _members.CreateAsync(Member.Create(seller ?? _seller, identity, "Mel", "mel@example.com", role,
            _clock.GetUtcNow()), Ct);

        return identity;
    }

    private async Task<Checkout> OpenAsync(ProductKind kind = ProductKind.Plan, int? trial = null, string country = "BR",
        Coupon? coupon = null, Customer? customer = null)
    {
        var product = Product.Create(_seller, "Pro", "The pro plan", kind, _owner, _clock.GetUtcNow());
        var price = Price.Create(product, new PriceTerms(1000, 300, kind == ProductKind.Plan ? PriceInterval.Monthly : null,
            trial, false), _owner, _clock.GetUtcNow());
        var checkout = Checkout.Open(_integration, new CheckoutTerms(price, 1, coupon, customer,
                customer is null ? "ada@example.com" : null, "user-42", new Dictionary<string, string> { ["k"] = "v" },
                "https://app.example.com/ok", "https://app.example.com/back", _clock.GetUtcNow().AddHours(2)),
            _clock.GetUtcNow());
        checkout.SetCustomerDetails("ada@example.com", "Ada", country, null);
        await _checkouts.CreateAsync(checkout, Ct);

        return checkout;
    }

    /// <summary>A Pix account in the seller's Pix order for BRL, as UC-21 will connect one.</summary>
    private async Task<PaymentAccount> PixAccountAsync()
    {
        var account = PaymentAccount.Connect(_seller, "fake", "creds", 1, new Dictionary<string, string>(),
            [PaymentMethodKind.Card, PaymentMethodKind.Pix], ["BRL"], _owner, _clock.GetUtcNow());
        await _orders.CreateAsync(new PaymentOrderEntry
        {
            Method = PaymentMethodKind.Pix,
            Currency = "BRL",
            PaymentAccount = account,
            Position = 1
        }, Ct);

        return account;
    }

    private Task<DataOutput<CheckoutPageCommandOutput?>> Pay(Checkout checkout,
        PaymentKind? method = PaymentKind.ManualPix) =>
        new PayCheckoutCommandHandler(Pages(), Payments(), ManualPix())
            .HandleAsync(new PayCheckoutCommand { CheckoutId = checkout.PublicId, Method = method }, Ct);

    /// <summary>Steps 1 to 3: manual Pix is on, and the customer chose it on a checkout.</summary>
    private async Task<(Checkout Checkout, Payment Payment)> WaitingAsync(ProductKind kind = ProductKind.Plan,
        Coupon? coupon = null)
    {
        await TurnOnAsync();
        var checkout = await OpenAsync(kind, coupon: coupon);
        var started = await Pay(checkout);
        Assert.Equal([CheckoutPageMessages.ManualPixWaiting], started.Messages);
        _events.Recorded.Clear();

        return (checkout, Assert.Single(_payments.Query()));
    }

    private Task<DataOutput<ManualPixPaymentCommandOutput?>> Confirm(Payment payment, Guid? member = null,
        Guid? sellerId = null) =>
        new ConfirmManualPixPaymentCommandHandler(Access(), ManualPix()).HandleAsync(
            new ConfirmManualPixPaymentCommand
            {
                SellerId = sellerId ?? _seller.PublicId,
                PaymentId = payment.PublicId,
                ActingIdentityId = member ?? _owner
            }, Ct);

    private Task<DataOutput<ManualPixPaymentCommandOutput?>> Reject(Payment payment, Guid? member = null,
        Guid? sellerId = null) =>
        new RejectManualPixPaymentCommandHandler(Access(), ManualPix()).HandleAsync(
            new RejectManualPixPaymentCommand
            {
                SellerId = sellerId ?? _seller.PublicId,
                PaymentId = payment.PublicId,
                ActingIdentityId = member ?? _owner
            }, Ct);

    private Task Expire() =>
        new ExpireCheckoutsJob(Pages(), Endings(), _clock, NullLogger<ExpireCheckoutsJob>.Instance).RunAsync(Ct);

    private Task<DataOutput<CheckoutCommandOutput?>> Cancel(Checkout checkout) =>
        new CancelCheckoutCommandHandler(new AppAccess(_integrations), Pages(), Endings(), _clock)
            .HandleAsync(new CancelCheckoutCommand
            {
                IntegrationId = _integration.PublicId,
                CheckoutId = checkout.PublicId
            }, Ct);

    private IEnumerable<ChangeEntry> History() =>
        _seller.Changes.Where(x => x.RecordKind == ChangeRecordKind.ManualPixPayment);

    // Steps 1 and 2: the offer (FR-CK-19).

    [UnitFact]
    public async Task GivenManualPixOnABrlCheckoutAndNoPixAccount_WhenThePageIsRead_ThenManualPixIsOffered()
    {
        // Given
        await TurnOnAsync();
        var checkout = await OpenAsync();

        // When
        var view = await Pages().ViewAsync(checkout, Ct);

        // Then
        Assert.True(view.ManualPixOffered);
        Assert.Null(view.ManualPix);
        Assert.DoesNotContain(PaymentMethodKind.Pix, view.Methods);
    }

    [UnitTheory]
    // AF-01: off, or never turned on.
    [InlineData("off")]
    [InlineData("never")]
    // AF-01: the currency is USD.
    [InlineData("usd")]
    // AF-01: a Pix payment account is available.
    [InlineData("pix-account")]
    // Nothing is due now, so there is no amount for the code to carry: a trial still to have, or a total of zero.
    [InlineData("trial")]
    [InlineData("free")]
    // AF-07: the seller is suspended.
    [InlineData("suspended")]
    public async Task GivenACheckoutManualPixIsNotFor_WhenThePageIsReadOrManualPixChosen_ThenItIsNotOfferedAndNothingStarts(
        string reason)
    {
        // Given
        if (reason != "never")
        {
            var manualPix = await TurnOnAsync();

            if (reason == "off")
            {
                manualPix.TurnOff(_owner, _clock.GetUtcNow());
            }
        }

        if (reason == "pix-account")
        {
            await PixAccountAsync();
        }

        var coupon = reason == "free"
            ? Coupon.Create(_seller, new CouponTerms("FREE", 100, null, null, CouponDuration.Once, null, null, 5), [],
                _owner, _clock.GetUtcNow())
            : null;
        var checkout = await OpenAsync(reason == "free" ? ProductKind.OneOff : ProductKind.Plan,
            reason == "trial" ? 14 : null, reason == "usd" ? "US" : "BR", coupon);

        if (reason == "suspended")
        {
            _seller.ChangeState(SellerState.Suspended, Guid.NewGuid(), _clock.GetUtcNow());
        }

        // When
        var view = await Pages().ViewAsync(checkout, Ct);
        var chosen = await Pay(checkout);

        // Then
        Assert.False(view.ManualPixOffered);
        Assert.Equal([reason == "suspended" ? CheckoutPageMessages.SellerCannotTakePayments : CheckoutPageMessages.ManualPixNotOffered],
            chosen.Errors);
        Assert.False(chosen.Data?.Checkout.ManualPixOffered ?? false);
        Assert.Equal(CheckoutState.Open, checkout.State);
        Assert.Empty(_payments.Query());
        Assert.Empty(_bills.Query());
        Assert.Empty(_customers.Query());
    }

    [UnitFact]
    public async Task GivenATrialTheCustomerAlreadyHad_WhenThePageIsRead_ThenManualPixIsOfferedForTheFirstPeriod()
    {
        // Given: FR-CK-25 charges at once then, so there is an amount.
        await TurnOnAsync();
        var customer = Customer.Create(_seller, "ada@example.com", "Ada", "BR", "user-42", _clock.GetUtcNow());
        await _customers.CreateAsync(customer, Ct);
        var checkout = await OpenAsync(trial: 14, customer: customer);
        customer.RecordTrial(checkout.Price.Product.Id);

        // When
        var view = await Pages().ViewAsync(checkout, Ct);

        // Then
        Assert.True(view.ManualPixOffered);
    }

    [UnitFact]
    public async Task GivenAPixAccountThatWasRemoved_WhenThePageIsRead_ThenManualPixIsOffered()
    {
        // Given: a removed account is not available (FR-CK-09).
        await TurnOnAsync();
        var account = await PixAccountAsync();
        account.Remove(_owner, _clock.GetUtcNow());
        var checkout = await OpenAsync();

        // When
        var view = await Pages().ViewAsync(checkout, Ct);

        // Then
        Assert.True(view.ManualPixOffered);
    }

    [UnitTheory]
    [InlineData(PaymentKind.Pix)]
    [InlineData(PaymentKind.PixAutomatico)]
    [InlineData(PaymentKind.PayPal)]
    public async Task GivenAMethodNotBuiltYet_WhenChosen_ThenItIsRefusedAndNothingStarts(PaymentKind method)
    {
        // Given
        await TurnOnAsync();
        var checkout = await OpenAsync();

        // When
        var chosen = await Pay(checkout, method);

        // Then
        Assert.Equal([CheckoutPageMessages.MethodNotOffered], chosen.Errors);
        Assert.Equal(CheckoutState.Open, checkout.State);
        Assert.Empty(_payments.Query());
    }

    // Steps 3 and 4: the pending payment and its BR Code.

    [UnitFact]
    public async Task GivenAnOfferedCheckout_WhenTheCustomerChoosesManualPix_ThenAPendingPaymentWaitsWithItsBrCode()
    {
        // Given
        await TurnOnAsync();
        var checkout = await OpenAsync();

        // When
        var started = await Pay(checkout);

        // Then: a Pending payment at no account, for the total, under a reference of its own.
        Assert.True(started.Success, string.Join(", ", started.Errors));
        Assert.Equal([CheckoutPageMessages.ManualPixWaiting], started.Messages);
        var payment = Assert.Single(_payments.Query());
        Assert.Equal((PaymentKind.ManualPix, PaymentState.Pending, 1000L), (payment.Method, payment.State, payment.Amount));
        Assert.Null(payment.PaymentAccount);
        Assert.Null(payment.ConfirmedBy);
        Assert.True(BrCode.IsReference(payment.CompanyReference!));
        Assert.Equal((CheckoutState.Processing, payment.IdempotencyKey, payment.CompanyReference),
            (checkout.State, checkout.AttemptKey, checkout.ConfirmationId));
        Assert.True(checkout.AwaitsManualPix);
        Assert.Same(payment.Bill, checkout.Bill);
        Assert.Equal((BillState.Open, 1000L, "BRL"), (payment.Bill.State, payment.Bill.Total, payment.Bill.Currency));

        // FR-CK-22: the seller's customer with that email is created, with the app's reference.
        var customer = Assert.Single(_customers.Query());
        Assert.Equal(("ada@example.com", "user-42"), (customer.Email, customer.Reference));
        Assert.Same(customer, checkout.Customer);

        // Step 4: the code carries the seller's key, the amount and the reference; the name and city in plain ASCII.
        var view = started.Data!.Checkout;
        Assert.Equal(CheckoutState.Processing, view.State);
        Assert.False(view.ManualPixOffered);
        Assert.Equal((payment.CompanyReference, 1000L), (view.ManualPix!.Reference, view.ManualPix.Amount));
        Assert.Equal(BrCode.Build(PixKey, "José Conceição", "São Paulo", 1000, payment.CompanyReference), view.ManualPix.Code);
        Assert.Contains("5914Jose Conceicao6009Sao Paulo", view.ManualPix.Code);
        Assert.Contains("540510.00", view.ManualPix.Code);

        // Nothing counts yet (BR-15): no subscription, no event, and no company was called.
        Assert.Empty(_subscriptions.Query());
        Assert.Empty(_events.Recorded);
    }

    [UnitFact]
    public async Task GivenACheckoutOfAnExistingCustomer_WhenTheCustomerChoosesManualPix_ThenThePaymentIsTheirs()
    {
        // Given: FR-CK-22.
        await TurnOnAsync();
        var customer = Customer.Create(_seller, "ada@example.com", "Ada", "BR", "user-42", _clock.GetUtcNow());
        await _customers.CreateAsync(customer, Ct);
        var checkout = await OpenAsync(customer: customer);

        // When
        await Pay(checkout);

        // Then
        Assert.Same(customer, Assert.Single(_payments.Query()).Bill.Customer);
        Assert.Single(_customers.Query());
    }

    [UnitFact]
    public async Task GivenACheckoutAwaitingManualPix_WhenThePageIsReadOrPaidAgain_ThenItShowsTheSameCodeAndNothingElseStarts()
    {
        // Given
        var (checkout, payment) = await WaitingAsync();
        var first = (await Pages().ViewAsync(checkout, Ct)).ManualPix!;

        // When
        var again = await Pay(checkout);
        var byCard = await Pay(checkout, PaymentKind.Card);
        var refreshed = await new RefreshCheckoutCommandHandler(Pages(), Payments())
            .HandleAsync(new RefreshCheckoutCommand { CheckoutId = checkout.PublicId }, Ct);

        // Then
        Assert.Equal([CheckoutPageMessages.NotPayable], again.Errors);
        Assert.Equal([CheckoutPageMessages.NotPayable], byCard.Errors);
        Assert.Equal([CheckoutPageMessages.Processing], refreshed.Messages);
        Assert.Equal(first, refreshed.Data!.Checkout.ManualPix);
        Assert.Equal(first, (await Pages().ViewAsync(checkout, Ct)).ManualPix);
        Assert.Same(payment, Assert.Single(_payments.Query()));
        Assert.Equal(PaymentState.Pending, payment.State);
    }

    [UnitFact]
    public async Task GivenAPendingPayment_WhenManualPixIsTurnedOff_ThenItsCodeIsStillShownAndItIsStillConfirmed()
    {
        // Given: UC-11 AF-03.
        var (checkout, payment) = await WaitingAsync();
        (await _manualPixes.Query().ToAsyncEnumerable().FirstAsync(Ct)).TurnOff(_owner, _clock.GetUtcNow());

        // When
        var view = await Pages().ViewAsync(checkout, Ct);
        var confirmed = await Confirm(payment);

        // Then
        Assert.NotNull(view.ManualPix);
        Assert.False(view.ManualPixOffered);
        Assert.True(confirmed.Success, string.Join(", ", confirmed.Errors));
        Assert.Equal(CheckoutState.Paid, checkout.State);
    }

    [UnitFact]
    public async Task GivenAnEmailThatIsACustomersAndUnproven_WhenManualPixIsChosen_ThenTheCodeIsAskedFirst()
    {
        // Given: FR-CK-37, as for a card.
        await TurnOnAsync();
        await _customers.CreateAsync(Customer.Create(_seller, "ada@example.com", "Ada", "BR", null, _clock.GetUtcNow()), Ct);
        var product = Product.Create(_seller, "Pro", null, ProductKind.Plan, _owner, _clock.GetUtcNow());
        var price = Price.Create(product, new PriceTerms(1000, 300, PriceInterval.Monthly, null, false), _owner,
            _clock.GetUtcNow());
        var checkout = Checkout.Open(_integration, new CheckoutTerms(price, 1, null, null, null, null,
            new Dictionary<string, string>(), "https://app.example.com/ok", "https://app.example.com/back",
            _clock.GetUtcNow().AddHours(2)), _clock.GetUtcNow());
        checkout.SetCustomerDetails("ada@example.com", "Ada", "BR", null);
        await _checkouts.CreateAsync(checkout, Ct);

        // When
        var chosen = await Pay(checkout);

        // Then
        Assert.Equal([CheckoutPageMessages.EmailCodeRequired], chosen.Errors);
        Assert.Empty(_payments.Query());
    }

    [UnitFact]
    public async Task GivenTwoPaymentsStartedAtOnce_WhenTheSecondLosesTheCheckout_ThenItIsRefused()
    {
        // Given
        await TurnOnAsync();
        var checkout = await OpenAsync();
        _transactions = new FailedTransactions();

        // When
        var chosen = await Pay(checkout);

        // Then
        Assert.Equal([CheckoutPageMessages.NotPayable], chosen.Errors);
    }

    // Steps 6 and 7: the confirmation (FR-CK-20, FR-CK-23).

    [UnitTheory]
    [InlineData(MemberRole.Owner)]
    [InlineData(MemberRole.Admin)]
    public async Task GivenAPendingPaymentOfAPlan_WhenAnOwnerOrAdminConfirmsIt_ThenTheCheckoutIsPaidAndTheSubscriptionStarts(
        MemberRole role)
    {
        // Given
        var (checkout, payment) = await WaitingAsync();
        var member = await MemberAsync(role);
        _clock.Advance(TimeSpan.FromMinutes(10));

        // When
        var confirmed = await Confirm(payment, member);

        // Then
        Assert.True(confirmed.Success, string.Join(", ", confirmed.Errors));
        Assert.Equal([ManualPixPaymentMessages.Confirmed], confirmed.Messages);
        Assert.Equal((payment.PublicId, PaymentState.Succeeded, false, CheckoutState.Paid),
            (confirmed.Data!.Payment.Id, confirmed.Data.Payment.State, confirmed.Data.Payment.ReturnOutsideMoneta,
                confirmed.Data.Payment.CheckoutState));
        Assert.Equal((PaymentState.Succeeded, member, _clock.GetUtcNow()),
            (payment.State, payment.ConfirmedBy, payment.SettledAt));
        Assert.Null(payment.RefundDueAt);
        Assert.Equal(CheckoutState.Paid, checkout.State);

        // As for any paid checkout: the subscription, with no saved method to be its default; its first bill paid.
        var subscription = Assert.Single(_subscriptions.Query());
        Assert.Equal(SubscriptionState.Active, subscription.State);
        Assert.Null(subscription.DefaultMethod);
        Assert.Same(subscription, checkout.Subscription);
        Assert.Equal((BillState.Paid, _clock.GetUtcNow()), (payment.Bill.State, payment.Bill.PaidAt));
        Assert.Same(subscription, payment.Bill.Subscription);
        Assert.Equal([EventTypes.CheckoutPaid, EventTypes.SubscriptionCreated], _events.Types);

        // FR-RP-04.
        var entry = Assert.Single(History());
        Assert.Equal((member, payment.PublicId), (entry.Actor, entry.RecordId));
        Assert.Contains("\"state\":\"Succeeded\"", entry.After);
    }

    [UnitFact]
    public async Task GivenAPendingPaymentOfAOneOffProductWithACoupon_WhenConfirmed_ThenThePaidBillIsRecordedAndTheCouponUsed()
    {
        // Given
        var coupon = Coupon.Create(_seller, new CouponTerms("HALF", 50, null, null, CouponDuration.Once, null, null, 5),
            [], _owner, _clock.GetUtcNow());
        var (checkout, payment) = await WaitingAsync(ProductKind.OneOff, coupon);

        // When
        var confirmed = await Confirm(payment);

        // Then
        Assert.True(confirmed.Success, string.Join(", ", confirmed.Errors));
        Assert.Equal((500L, PaymentState.Succeeded), (payment.Amount, payment.State));
        Assert.Equal((CheckoutState.Paid, BillState.Paid), (checkout.State, checkout.Bill!.State));
        Assert.Empty(_subscriptions.Query());
        Assert.Equal(1, coupon.Uses);
        Assert.Equal([EventTypes.CheckoutPaid, EventTypes.BillPaid], _events.Types);
    }

    // AF-02.

    [UnitTheory]
    [InlineData(MemberRole.Owner)]
    [InlineData(MemberRole.Admin)]
    public async Task GivenAPendingPayment_WhenAnOwnerOrAdminRejectsIt_ThenItFailsAndTheCheckoutMayBePaidAgain(
        MemberRole role)
    {
        // Given
        var (checkout, payment) = await WaitingAsync();
        var member = await MemberAsync(role);
        _clock.Advance(TimeSpan.FromMinutes(10));

        // When
        var rejected = await Reject(payment, member);

        // Then
        Assert.True(rejected.Success, string.Join(", ", rejected.Errors));
        Assert.Equal([ManualPixPaymentMessages.Rejected], rejected.Messages);
        Assert.Equal((PaymentState.Failed, CheckoutState.Failed, false),
            (rejected.Data!.Payment.State, rejected.Data.Payment.CheckoutState, rejected.Data.Payment.ReturnOutsideMoneta));
        Assert.Equal((PaymentState.Failed, member, _clock.GetUtcNow(), Payment.RejectedReason),
            (payment.State, payment.ConfirmedBy, payment.SettledAt, payment.FailureReason));
        Assert.Equal((CheckoutState.Failed, Payment.RejectedReason), (checkout.State, checkout.FailureCode));
        Assert.False(checkout.AwaitsManualPix);
        Assert.Empty(_subscriptions.Query());
        Assert.Equal([EventTypes.CheckoutFailed], _events.Types);
        Assert.Contains("\"state\":\"Failed\"", Assert.Single(History()).After);

        // The checkout may be paid again until it expires: manual Pix is offered again, under a new reference.
        var view = await Pages().ViewAsync(checkout, Ct);
        Assert.True(view.ManualPixOffered);
        Assert.Null(view.ManualPix);
        var again = await Pay(checkout);
        Assert.Equal([CheckoutPageMessages.ManualPixWaiting], again.Messages);
        var second = Assert.Single(_payments.Query(), x => x.State == PaymentState.Pending);
        Assert.NotEqual(payment.CompanyReference, second.CompanyReference);
        Assert.Equal(BillState.Void, payment.Bill.State);
    }

    // AF-03.

    [UnitFact]
    public async Task GivenAViewer_WhenTheyConfirmOrReject_ThenTheyAreRefusedAndNothingChanges()
    {
        // Given
        var (checkout, payment) = await WaitingAsync();
        var viewer = await MemberAsync(MemberRole.Viewer);

        // When
        var confirmed = await Confirm(payment, viewer);
        var rejected = await Reject(payment, viewer);

        // Then
        Assert.Equal([SellerAccessMessages.RoleForbids], confirmed.Errors);
        Assert.Equal([SellerAccessMessages.RoleForbids], rejected.Errors);
        AssertUntouched(checkout, payment);
    }

    // AF-04.

    [UnitTheory]
    [InlineData("other-seller")]
    [InlineData("unknown")]
    [InlineData("card")]
    [InlineData("not-a-member")]
    public async Task GivenAPaymentOfAnotherSellerOrNone_WhenConfirmedOrRejected_ThenItIsNotFoundAndNothingChanges(
        string which)
    {
        // Given
        var (checkout, payment) = await WaitingAsync();
        var other = Seller.Create("Beta", "BR", _clock.GetUtcNow());
        var otherOwner = await MemberAsync(MemberRole.Owner, other);
        var card = Payment.Start(payment.Bill, PaymentAccount.Connect(_seller, "fake", "creds", 1,
                new Dictionary<string, string>(), [PaymentMethodKind.Card], ["BRL"], _owner, _clock.GetUtcNow()),
            Guid.NewGuid(), _clock.GetUtcNow());
        await _payments.CreateAsync(card, Ct);
        var unknown = Payment.ByManualPix(payment.Bill, "NEVERSAVED", _clock.GetUtcNow());

        var (target, member, sellerId) = which switch
        {
            // The other seller's Owner names this seller's payment in their own seller.
            "other-seller" => (payment, otherOwner, other.PublicId),
            "unknown" => (unknown, _owner, _seller.PublicId),
            // A card payment is not a manual Pix payment.
            "card" => (card, _owner, _seller.PublicId),
            // The other seller's Owner is no member of this one.
            _ => (payment, otherOwner, _seller.PublicId)
        };

        // When
        var confirmed = await Confirm(target, member, sellerId);
        var rejected = await Reject(target, member, sellerId);

        // Then
        var expected = which == "not-a-member" ? SellerAccessMessages.NotFound : ManualPixPaymentMessages.NotFound;
        Assert.Equal([expected], confirmed.Errors);
        Assert.Equal([expected], rejected.Errors);
        Assert.Equal(404, ManualPixPaymentMessages.StatusCodes[expected]);
        AssertUntouched(checkout, payment);
        Assert.Equal(PaymentState.Pending, card.State);
    }

    // AF-05.

    [UnitTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task GivenAPaymentAlreadyConfirmedOrRejected_WhenConfirmedOrRejectedAgain_ThenItIsAConflictAndNothingChanges(
        bool confirmedFirst)
    {
        // Given
        var (checkout, payment) = await WaitingAsync();
        var first = confirmedFirst ? await Confirm(payment) : await Reject(payment);
        Assert.True(first.Success, string.Join(", ", first.Errors));
        var admin = await MemberAsync(MemberRole.Admin);
        var before = (payment.State, payment.ConfirmedBy, payment.SettledAt, checkout.State, _events.Recorded.Count,
            History().Count(), _subscriptions.Query().Count());
        _clock.Advance(TimeSpan.FromMinutes(1));

        // When
        var confirmed = await Confirm(payment, admin);
        var rejected = await Reject(payment, admin);

        // Then
        Assert.Equal([ManualPixPaymentMessages.AlreadySettled], confirmed.Errors);
        Assert.Equal([ManualPixPaymentMessages.AlreadySettled], rejected.Errors);
        Assert.Equal(409, ManualPixPaymentMessages.StatusCodes[ManualPixPaymentMessages.AlreadySettled]);
        Assert.Equal(before, (payment.State, payment.ConfirmedBy, payment.SettledAt, checkout.State,
            _events.Recorded.Count, History().Count(), _subscriptions.Query().Count()));
    }

    [UnitTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task GivenAnotherChangeSavedFirst_WhenConfirmedOrRejected_ThenItIsAConflict(bool confirm)
    {
        // Given: of two members at once, or a member and the scheduler, one save wins.
        var (_, payment) = await WaitingAsync();
        _transactions = new FailedTransactions();

        // When
        var result = confirm ? await Confirm(payment) : await Reject(payment);

        // Then
        Assert.Equal([ManualPixPaymentMessages.ChangedMeanwhile], result.Errors);
        Assert.Equal(409, ManualPixPaymentMessages.StatusCodes[ManualPixPaymentMessages.ChangedMeanwhile]);
    }

    [UnitTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task GivenACheckoutReadWhileItChanged_WhenConfirmedOrRejected_ThenItIsAConflictAndNothingChanges(
        bool confirm)
    {
        // Given: a Pending payment's checkout waits for it or ended; this one is read as neither.
        var (checkout, payment) = await WaitingAsync();
        checkout.Fail("changed");

        // When
        var result = confirm ? await Confirm(payment) : await Reject(payment);

        // Then
        Assert.Equal([ManualPixPaymentMessages.ChangedMeanwhile], result.Errors);
        Assert.Equal((PaymentState.Pending, null, null), (payment.State, payment.ConfirmedBy, payment.RefundDueAt));
        Assert.Empty(_events.Recorded);
        Assert.Empty(History());
    }

    // AF-06 (FR-CK-31).

    [UnitFact]
    public async Task GivenACheckoutAwaitingManualPix_WhenItsExpiryPasses_ThenItExpiresAndThePaymentStaysPending()
    {
        // Given
        var (checkout, payment) = await WaitingAsync();
        _clock.Advance(TimeSpan.FromHours(2));

        // When
        await Expire();
        var view = await Pages().ViewAsync(checkout, Ct);

        // Then: FR-CK-20 keeps the payment Pending until a member confirms or rejects it.
        Assert.Equal((CheckoutState.Expired, BillState.Void), (checkout.State, checkout.Bill!.State));
        Assert.Equal(PaymentState.Pending, payment.State);
        Assert.Equal([EventTypes.CheckoutExpired], _events.Types);
        Assert.False(view.ManualPixOffered);
        Assert.Null(view.ManualPix);
    }

    [UnitTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task GivenAnEndedCheckout_WhenItsManualPixPaymentIsConfirmed_ThenItIsRecordedOwedBackAndNothingStarts(
        bool expired)
    {
        // Given
        var (checkout, payment) = await WaitingAsync();

        if (expired)
        {
            _clock.Advance(TimeSpan.FromHours(2));
            await Expire();
        }
        else
        {
            Assert.True((await Cancel(checkout)).Success);
        }

        _events.Recorded.Clear();
        _clock.Advance(TimeSpan.FromMinutes(30));

        // When
        var confirmed = await Confirm(payment);

        // Then: the confirmation is recorded, and the seller is shown that the money must be returned outside Moneta.
        Assert.True(confirmed.Success, string.Join(", ", confirmed.Errors));
        Assert.Equal([ManualPixPaymentMessages.ConfirmedLate], confirmed.Messages);
        Assert.Equal(200, ManualPixPaymentMessages.StatusCodes[ManualPixPaymentMessages.ConfirmedLate]);
        var ended = expired ? CheckoutState.Expired : CheckoutState.Canceled;
        Assert.Equal((PaymentState.Succeeded, true, ended),
            (confirmed.Data!.Payment.State, confirmed.Data.Payment.ReturnOutsideMoneta, confirmed.Data.Payment.CheckoutState));
        Assert.Equal((PaymentState.Succeeded, _owner, _clock.GetUtcNow(), _clock.GetUtcNow()),
            (payment.State, payment.ConfirmedBy, payment.SettledAt, payment.RefundDueAt!.Value));

        // The checkout stays ended and nothing is created (UC-25 AF-06); no event names what happened (§5.9).
        Assert.Equal((ended, BillState.Void), (checkout.State, checkout.Bill!.State));
        Assert.Null(checkout.Subscription);
        Assert.Empty(_subscriptions.Query());
        Assert.Empty(_events.Recorded);
        Assert.Contains("\"returnOutsideMoneta\":true", Assert.Single(History()).After);
    }

    [UnitFact]
    public async Task GivenAManualPixPaymentOwedBack_WhenTheRefundJobRuns_ThenMonetaNeverRefundsItItself()
    {
        // Given: FR-RF-14.
        var (_, payment) = await WaitingAsync();
        _clock.Advance(TimeSpan.FromHours(2));
        await Expire();
        Assert.True((await Confirm(payment)).Success);

        // When
        var owed = await Refunds().OwedAsync(50, Ct);
        await new SettleRefundsJob(Refunds(), _clock, NullLogger<SettleRefundsJob>.Instance).RunAsync(Ct);

        // Then
        Assert.Empty(owed);
        Assert.Empty(_refunds.Query());
        Assert.Empty(payment.Refunds);
        Assert.True(payment.ReturnOutsideMoneta);
    }

    [UnitFact]
    public async Task GivenAConfirmedManualPixPayment_WhenAMemberAsksItsRefundThroughACompany_ThenNothingIsRefunded()
    {
        // Given: recording a manual Pix refund (FR-RF-07) is a later release; no company took this payment.
        var (_, payment) = await WaitingAsync();
        Assert.True((await Confirm(payment)).Success);
        _events.Recorded.Clear();

        // When
        var refund = await new RefundPaymentCommandHandler(Access(), Refunds()).HandleAsync(new RefundPaymentCommand
        {
            SellerId = _seller.PublicId,
            PaymentId = payment.PublicId,
            ActingIdentityId = _owner
        }, Ct);

        // Then
        Assert.Equal([RefundMessages.CompanyUnavailable], refund.Errors);
        Assert.Empty(_refunds.Query());
        Assert.Empty(payment.Refunds);
        Assert.Equal(payment.Amount, payment.Refundable);
        Assert.Empty(_events.Recorded);
    }

    [UnitFact]
    public async Task GivenAnExpiredCheckout_WhenItsManualPixPaymentIsRejected_ThenThePaymentFailsAndTheCheckoutStaysExpired()
    {
        // Given
        var (checkout, payment) = await WaitingAsync();
        _clock.Advance(TimeSpan.FromHours(2));
        await Expire();
        _events.Recorded.Clear();

        // When
        var rejected = await Reject(payment);

        // Then
        Assert.True(rejected.Success, string.Join(", ", rejected.Errors));
        Assert.Equal([ManualPixPaymentMessages.Rejected], rejected.Messages);
        Assert.Equal((PaymentState.Failed, _owner), (payment.State, payment.ConfirmedBy));
        Assert.Null(payment.RefundDueAt);
        Assert.Equal(CheckoutState.Expired, checkout.State);
        Assert.Empty(_events.Recorded);
        Assert.Single(History());
    }

    // AF-07 (FR-PL-12, FR-PL-14).

    [UnitFact]
    public async Task GivenASuspendedSeller_WhenAMemberConfirmsOrRejects_ThenTheyAreRefusedAndNothingChanges()
    {
        // Given
        var (checkout, payment) = await WaitingAsync();
        _seller.ChangeState(SellerState.Suspended, Guid.NewGuid(), _clock.GetUtcNow());

        // When
        var confirmed = await Confirm(payment);
        var rejected = await Reject(payment);

        // Then
        Assert.Equal([SellerAccessMessages.Suspended], confirmed.Errors);
        Assert.Equal([SellerAccessMessages.Suspended], rejected.Errors);
        Assert.Equal(403, ManualPixPaymentMessages.StatusCodes[SellerAccessMessages.Suspended]);
        AssertUntouched(checkout, payment);
    }

    // The scheduler's other passes leave a manual Pix payment alone.

    [UnitFact]
    public async Task GivenACheckoutAwaitingManualPix_WhenThePaymentsOfUnknownOutcomeAreSettled_ThenItIsNotAmongThem()
    {
        // Given
        await WaitingAsync();
        _clock.Advance(TimeSpan.FromHours(1));

        // When
        var unsettled = await Payments().UnsettledAsync(_clock.GetUtcNow(), 100, Ct);

        // Then
        Assert.Empty(unsettled);
    }

    private void AssertUntouched(Checkout checkout, Payment payment)
    {
        Assert.Equal((PaymentState.Pending, null, null), (payment.State, payment.ConfirmedBy, payment.SettledAt));
        Assert.Equal(CheckoutState.Processing, checkout.State);
        Assert.True(checkout.AwaitsManualPix);
        Assert.Empty(_subscriptions.Query());
        Assert.Empty(_events.Recorded);
        Assert.Empty(History());
    }
}
