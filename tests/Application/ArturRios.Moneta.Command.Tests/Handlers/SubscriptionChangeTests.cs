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
using ArturRios.Moneta.Shared.Sellers;
using ArturRios.Output;
using ArturRios.Util.Test.Attributes;
using ArturRios.Util.Test.Mock;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace ArturRios.Moneta.Command.Tests.Handlers;

/// <summary>UC-28: the customer, the seller's app or a member changes a subscription's price, seats or coupon.</summary>
public class SubscriptionChangeTests
{
    private static readonly DateTimeOffset s_start = new(2027, 3, 1, 12, 0, 0, TimeSpan.Zero);
    private readonly FakeTimeProvider _clock = new(s_start);
    private readonly AsyncFakeRepository<Subscription, long> _subscriptions = new();
    private readonly AsyncFakeRepository<Bill, long> _bills = new();
    private readonly AsyncFakeRepository<Payment, long> _payments = new();
    private readonly AsyncFakeRepository<Price, long> _prices = new();
    private readonly AsyncFakeRepository<Coupon, long> _coupons = new();
    private readonly AsyncFakeRepository<Integration, long> _integrations = new();
    private readonly AsyncFakeRepository<Member, long> _members = new();
    private readonly AsyncFakeRepository<FormerMember, long> _formerMembers = new();
    private readonly AsyncFakeRepository<Checkout, long> _checkouts = new();
    private readonly AsyncFakeRepository<PaymentOrderEntry, long> _orders = new();
    private readonly AsyncFakeRepository<Customer, long> _customers = new();
    private readonly AsyncFakeRepository<PaymentMethod, long> _methods = new();
    private readonly AccountGateways _gateways = new();
    private readonly RecordingEvents _events = new();
    private readonly Guid _person = Guid.NewGuid();
    private readonly Seller _seller;
    private readonly Product _product;
    private readonly PaymentAccount _account;
    private readonly Customer _customer;
    private readonly Integration _app;

    public SubscriptionChangeTests()
    {
        _seller = Seller.Create("Alpha", "BR", s_start.AddYears(-1));
        _product = Product.Create(_seller, "Pro", null, ProductKind.Plan, _person, s_start);
        _account = PaymentAccount.Connect(_seller, "stripe", "creds", 1, new Dictionary<string, string>(),
            [PaymentMethodKind.Card], ["BRL", "USD"], _person, s_start);
        _customer = Customer.Create(_seller, "ada@example.com", "Ada", "BR", null, s_start);
        _app = Integration.Create(_seller, "App", _person, s_start);
        _integrations.CreateAsync(_app).GetAwaiter().GetResult();
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private FakePaymentGateway Gateway => _gateways.For(_account);

    private SubscriptionChanges Changes() => new(_subscriptions, _bills, _payments, _prices, _coupons, _gateways,
        _events, new TestTransactions(), _clock);

    private Price PriceOf(long brl, PriceInterval? interval = PriceInterval.Monthly, bool perSeat = false,
        long? usd = null, Product? product = null)
    {
        var price = Price.Create(product ?? _product, new PriceTerms(brl, usd, interval, null, perSeat), _person,
            s_start);
        _prices.CreateAsync(price).GetAwaiter().GetResult();

        return price;
    }

    private Coupon CouponOf(string code, decimal? percent = 10m, long? amount = null, string? currency = null)
    {
        var coupon = Coupon.Create(_seller, new CouponTerms(code, percent, amount, currency,
            CouponDuration.Repeating, 3, null, null), [], _person, s_start);
        _coupons.CreateAsync(coupon).GetAwaiter().GetResult();

        return coupon;
    }

    /// <summary>A subscription started at the start of March, paid by card; March has 31 days.</summary>
    private async Task<Subscription> SubscribeAsync(Price price, int quantity = 1, bool card = true,
        bool trial = false, Customer? customer = null)
    {
        var checkout = Checkout.Open(_app, new CheckoutTerms(price, quantity, null, null, "ada@example.com", null,
            new Dictionary<string, string>(), "https://app.example.com/ok", "https://app.example.com/back",
            s_start.AddHours(2)), s_start);
        checkout.SetCustomerDetails("ada@example.com", "Ada", "BR", null);
        var method = card
            ? PaymentMethod.Card(customer ?? _customer, _account, "pm_1", "cus_1", "visa", "4242", 12, 2030, "BR",
                s_start)
            : null;
        var subscription = Subscription.Start(checkout, customer ?? _customer, method, trial, s_start);
        subscription.UseMethods(method, null);
        await _subscriptions.CreateAsync(subscription, Ct);

        return subscription;
    }

    private void Halfway() => _clock.SetUtcNow(s_start.AddDays(15.5));

    private Task<DataOutput<SubscriptionChangeCommandOutput?>> CustomerChangesAsync(
        Subscription subscription, Guid? priceId, int? quantity = null, Guid? customerId = null) =>
        new ChangeCustomerSubscriptionCommandHandler(Changes()).HandleAsync(new ChangeCustomerSubscriptionCommand
        {
            SubscriptionId = subscription.PublicId,
            CustomerId = customerId ?? _customer.PublicId,
            PriceId = priceId,
            Quantity = quantity
        }, Ct);

    private Task<DataOutput<SubscriptionChangeCommandOutput?>> AppChangesAsync(
        Guid subscriptionId, Guid? priceId, int? quantity = null) =>
        new ChangeAppSubscriptionCommandHandler(new AppAccess(_integrations), Changes()).HandleAsync(
            new ChangeAppSubscriptionCommand
            {
                SubscriptionId = subscriptionId,
                IntegrationId = _app.PublicId,
                PriceId = priceId,
                Quantity = quantity
            }, Ct);

    private Task<DataOutput<SubscriptionChangeCommandOutput?>> AppSetsCouponAsync(
        Subscription subscription, string? code) =>
        new SetAppSubscriptionCouponCommandHandler(new AppAccess(_integrations), Changes()).HandleAsync(
            new SetAppSubscriptionCouponCommand
            {
                SubscriptionId = subscription.PublicId,
                IntegrationId = _app.PublicId,
                CouponCode = code
            }, Ct);

    private Task<DataOutput<SubscriptionChangeCommandOutput?>> MemberChangesAsync(
        Subscription subscription, MemberRole role, ChangeSellerSubscriptionCommand command)
    {
        _members.CreateAsync(Member.Create(_seller, _person, "Ada", "ada@example.com", role, s_start))
            .GetAwaiter().GetResult();
        command.SellerId = _seller.PublicId;
        command.SubscriptionId = subscription.PublicId;
        command.ActingIdentityId = _person;

        return new ChangeSellerSubscriptionCommandHandler(new SellerAccess(_members, _formerMembers), Changes(),
                new SubscriptionHistory(_subscriptions, _clock))
            .HandleAsync(command, Ct);
    }

    private Task SettleAsync() =>
        new SettlePaymentsJob(new CheckoutPayments(new CheckoutPages(_checkouts, _orders,
                new AsyncFakeRepository<ManualPix, long>(), _customers, _clock), _checkouts,
                _customers, _methods, _subscriptions, _bills, _payments, _gateways, _events, new TestLinks(),
                new TestTransactions(), _clock),
            new Renewals(_subscriptions, _bills, _payments, new AsyncFakeRepository<OutgoingEmail, long>(),
                _gateways, _events, new RecordingOutbox(), new TestLinks(), new TestTransactions(), _clock,
                Changes()), _clock, NullLogger<SettlePaymentsJob>.Instance).RunAsync(Ct);

    [UnitFact]
    public async Task GivenAnUpgradeHalfwayThroughTheMonth_WhenTheCustomerAsks_ThenTheDifferenceIsChargedAndApplied()
    {
        // Given
        var subscription = await SubscribeAsync(PriceOf(5_100));
        var higher = PriceOf(10_000);
        Halfway();

        // When
        var output = await CustomerChangesAsync(subscription, higher.PublicId);

        // Then
        Assert.True(output.Success);
        Assert.Equal(SubscriptionChangeMessages.Changed, Assert.Single(output.Messages));
        Assert.Same(higher, subscription.Price);
        var bill = Assert.Single(_bills.Query());
        Assert.Equal((BillReason.Change, BillState.Paid, 2_450L), (bill.Reason, bill.State, bill.Total));
        var payment = Assert.Single(_payments.Query());
        Assert.Equal((PaymentState.Succeeded, 2_450L), (payment.State, payment.Amount));
        var call = Assert.Single(Gateway.Calls, x => x.Operation == GatewayOperations.ChargeSavedMethod);
        var request = Assert.IsType<SavedMethodCharge>(call.Request);
        Assert.Equal(("pm_1", 2_450L, "BRL"), (request.MethodToken, request.Amount.Amount, request.Amount.CurrencyCode));
        Assert.Equal([EventTypes.BillPaid, EventTypes.SubscriptionUpdated], _events.Types);
        Assert.Equal(higher.PublicId, output.Data!.Subscription!.PriceId);
        Assert.Equal(bill.PublicId, output.Data.Bill!.Id);
    }

    [UnitFact]
    public async Task GivenACheaperPrice_WhenTheCustomerAsks_ThenItIsScheduledForTheRenewalAndNothingIsCharged()
    {
        var current = PriceOf(5_000);
        var subscription = await SubscribeAsync(current);
        var cheaper = PriceOf(3_000);
        Halfway();

        var output = await CustomerChangesAsync(subscription, cheaper.PublicId);

        Assert.Equal(SubscriptionChangeMessages.Scheduled, Assert.Single(output.Messages));
        Assert.Same(current, subscription.Price);
        Assert.Same(cheaper, subscription.ScheduledPrice);
        Assert.Empty(_bills.Query());
        Assert.Empty(Gateway.Calls);
        Assert.Equal([EventTypes.SubscriptionUpdated], _events.Types);
        Assert.Equal(cheaper.PublicId, output.Data!.Subscription!.ScheduledPriceId);
        Assert.Null(output.Data.Bill);
    }

    [UnitFact]
    public async Task GivenAScheduledChange_WhenTheCurrentTermsAreAsked_ThenNothingIsScheduledAnyMore()
    {
        var current = PriceOf(5_000);
        var subscription = await SubscribeAsync(current);
        await CustomerChangesAsync(subscription, PriceOf(3_000).PublicId);

        var output = await CustomerChangesAsync(subscription, current.PublicId);

        Assert.Equal(SubscriptionChangeMessages.Kept, Assert.Single(output.Messages));
        Assert.Null(subscription.ScheduledPrice);
    }

    [UnitFact]
    public async Task GivenAMonthlySubscription_WhenMovedToYearly_ThenAYearStartsTodayChargedLessTheUnusedMonth()
    {
        var subscription = await SubscribeAsync(PriceOf(5_000));
        var yearly = PriceOf(50_000, PriceInterval.Yearly);
        Halfway();

        var output = await CustomerChangesAsync(subscription, yearly.PublicId);

        Assert.Equal(SubscriptionChangeMessages.Changed, Assert.Single(output.Messages));
        Assert.Equal(47_500, Assert.Single(_bills.Query()).Total);
        Assert.Equal(_clock.GetUtcNow(), subscription.CurrentPeriodStart);
        Assert.Equal(_clock.GetUtcNow().AddYears(1), subscription.CurrentPeriodEnd);
    }

    [UnitFact]
    public async Task GivenATrial_WhenTheCustomerUpgrades_ThenItAppliesAtOnceAndNothingIsCharged()
    {
        var subscription = await SubscribeAsync(PriceOf(5_000), trial: true);
        var higher = PriceOf(9_000);

        var output = await CustomerChangesAsync(subscription, higher.PublicId);

        Assert.Equal(SubscriptionChangeMessages.Changed, Assert.Single(output.Messages));
        Assert.Same(higher, subscription.Price);
        Assert.Empty(_bills.Query());
        Assert.Empty(Gateway.Calls);
    }

    [UnitTheory]
    [InlineData("declined")]
    [InlineData("needs-customer")]
    [InlineData("company-failure")]
    public async Task GivenTheChargeFails_WhenTheCustomerUpgrades_ThenNothingChangesAndTheyAreTold(string failure)
    {
        var current = PriceOf(5_000);
        var subscription = await SubscribeAsync(current);
        Gateway.Script(GatewayOperations.ChargeSavedMethod, failure switch
        {
            "declined" => GatewayResult<GatewayPayment>.Declined("card_declined"),
            "needs-customer" => GatewayResult<GatewayPayment>.NeedsCustomer("pi_secret"),
            _ => GatewayResult<GatewayPayment>.Unavailable("down", outcomeUnknown: false)
        });
        Halfway();

        var output = await CustomerChangesAsync(subscription, PriceOf(9_000).PublicId);

        Assert.Equal(SubscriptionChangeMessages.Declined, Assert.Single(output.Errors));
        Assert.Same(current, subscription.Price);
        Assert.Equal(BillState.Void, Assert.Single(_bills.Query()).State);
        Assert.Equal(PaymentState.Failed, Assert.Single(_payments.Query()).State);
        Assert.Equal([EventTypes.PaymentFailed], _events.Types);
    }

    [UnitFact]
    public async Task GivenNoCard_WhenTheCustomerUpgrades_ThenNothingIsBilledAndTheyAreAskedToAddOne()
    {
        var subscription = await SubscribeAsync(PriceOf(5_000), card: false);
        Halfway();

        var output = await CustomerChangesAsync(subscription, PriceOf(9_000).PublicId);

        Assert.Equal(SubscriptionChangeMessages.NoCard, Assert.Single(output.Errors));
        Assert.Empty(_bills.Query());
    }

    [UnitFact]
    public async Task GivenAPendingCharge_WhenItIsConfirmedLater_ThenTheChangeAppliesThen()
    {
        var current = PriceOf(5_000);
        var subscription = await SubscribeAsync(current);
        var higher = PriceOf(9_000);
        Gateway.Script(GatewayOperations.ChargeSavedMethod, GatewayResult<GatewayPayment>.Succeeded(
            new GatewayPayment { PaymentId = "pi_wait", Amount = new Money(2_000, "BRL"), State = GatewayPaymentStates.Pending }));
        Halfway();

        var output = await CustomerChangesAsync(subscription, higher.PublicId);
        var second = await CustomerChangesAsync(subscription, PriceOf(12_000).PublicId);

        Assert.Equal(SubscriptionChangeMessages.Waiting, Assert.Single(output.Messages));
        Assert.Equal(SubscriptionChangeMessages.ChangeWaiting, Assert.Single(second.Errors));
        Assert.Same(current, subscription.Price);
        Assert.Equal(BillState.Open, Assert.Single(_bills.Query()).State);

        Gateway.Script(GatewayOperations.GetPayment, GatewayResult<GatewayPayment>.Succeeded(new GatewayPayment
        {
            PaymentId = "pi_wait",
            Amount = new Money(2_000, "BRL"),
            State = GatewayPaymentStates.Succeeded
        }));
        _clock.Advance(TimeSpan.FromHours(1));
        await SettleAsync();

        Assert.Same(higher, subscription.Price);
        Assert.Equal(BillState.Paid, Assert.Single(_bills.Query()).State);
        Assert.Equal(PaymentState.Succeeded, Assert.Single(_payments.Query()).State);
        Assert.Equal([EventTypes.BillPaid, EventTypes.SubscriptionUpdated], _events.Types);
    }

    [UnitFact]
    public async Task GivenAPendingCharge_WhenItFailsLater_ThenTheChangeIsDroppedAndTheBillVoided()
    {
        var current = PriceOf(5_000);
        var subscription = await SubscribeAsync(current);
        Gateway.Script(GatewayOperations.ChargeSavedMethod, GatewayResult<GatewayPayment>.Unavailable("timeout",
            outcomeUnknown: true));
        Halfway();
        await CustomerChangesAsync(subscription, PriceOf(9_000).PublicId);

        Gateway.Script(GatewayOperations.FindPayment, GatewayResult<GatewayPayment?>.Succeeded(null));
        _clock.Advance(TimeSpan.FromHours(1));
        await SettleAsync();

        Assert.Same(current, subscription.Price);
        Assert.Equal(BillState.Void, Assert.Single(_bills.Query()).State);
        Assert.Equal(PaymentState.Failed, Assert.Single(_payments.Query()).State);
        Assert.Single(Gateway.Calls, x => x.Operation == GatewayOperations.ChargeSavedMethod);
    }

    [UnitFact]
    public async Task GivenAPriceThatCannotBeChosen_WhenAsked_ThenTheChangeIsRefusedWith422()
    {
        var subscription = await SubscribeAsync(PriceOf(5_000));
        var archived = PriceOf(9_000);
        archived.Archive(_person, s_start);
        var dollarsOnly = Price.Create(_product, new PriceTerms(null, 900, PriceInterval.Monthly, null, false),
            _person, s_start);
        await _prices.CreateAsync(dollarsOnly, Ct);
        var oneOff = PriceOf(9_000, interval: null);

        foreach (var price in new[] { archived, dollarsOnly, oneOff })
        {
            var output = await CustomerChangesAsync(subscription, price.PublicId);

            Assert.Equal(SubscriptionChangeMessages.PriceUnavailable, Assert.Single(output.Errors));
        }

        Assert.Empty(_bills.Query());
    }

    [UnitFact]
    public async Task GivenAnArchivedCurrentPrice_WhenSeatsAreAdded_ThenTheCustomerKeepsTheirPrice()
    {
        var current = PriceOf(1_000, perSeat: true);
        var subscription = await SubscribeAsync(current, quantity: 2);
        current.Archive(_person, s_start);
        Halfway();

        var output = await CustomerChangesAsync(subscription, null, 3);

        Assert.Equal(SubscriptionChangeMessages.Changed, Assert.Single(output.Messages));
        Assert.Equal(3, subscription.Quantity);
        Assert.Equal(500, Assert.Single(_bills.Query()).Total);
    }

    [UnitTheory]
    [InlineData(0, true)]
    [InlineData(2, false)]
    public async Task GivenAQuantityAPriceCannotHave_WhenAsked_ThenItIsRefusedWith400(int quantity, bool perSeat)
    {
        var subscription = await SubscribeAsync(PriceOf(5_000, perSeat: perSeat));

        var output = await CustomerChangesAsync(subscription, null, quantity);

        Assert.Equal(SubscriptionChangeMessages.QuantityInvalid, Assert.Single(output.Errors));
    }

    [UnitFact]
    public async Task GivenNeitherPriceNorQuantity_WhenAsked_ThenItIsRefused()
    {
        var subscription = await SubscribeAsync(PriceOf(5_000));

        var output = await CustomerChangesAsync(subscription, null);

        Assert.Equal(SubscriptionChangeMessages.NothingToChange, Assert.Single(output.Errors));
    }

    [UnitFact]
    public async Task GivenAnotherSellersPrice_WhenAsked_ThenItIsAsIfThePriceDidNotExist()
    {
        var subscription = await SubscribeAsync(PriceOf(5_000));
        var other = Seller.Create("Beta", "BR", s_start);
        var theirs = PriceOf(9_000, product: Product.Create(other, "Max", null, ProductKind.Plan, _person, s_start));

        var output = await CustomerChangesAsync(subscription, theirs.PublicId);

        Assert.Equal(SubscriptionChangeMessages.PriceNotFound, Assert.Single(output.Errors));
    }

    [UnitFact]
    public async Task GivenAnotherCustomersSubscription_WhenTheCustomerAsks_ThenItIsAsIfItDidNotExist()
    {
        var other = Customer.Create(_seller, "bob@example.com", "Bob", "BR", null, s_start);
        var subscription = await SubscribeAsync(PriceOf(5_000), customer: other);

        var output = await CustomerChangesAsync(subscription, PriceOf(9_000).PublicId);

        Assert.Equal(SubscriptionChangeMessages.SubscriptionNotFound, Assert.Single(output.Errors));
        Assert.Empty(Gateway.Calls);
    }

    [UnitTheory]
    [InlineData(SubscriptionState.Suspended)]
    [InlineData(SubscriptionState.Canceled)]
    public async Task GivenASuspendedOrCanceledSubscription_WhenAsked_ThenItCannotBeChanged(SubscriptionState state)
    {
        var subscription = await SubscribeAsync(PriceOf(5_000));

        if (state == SubscriptionState.Suspended)
        {
            subscription.Suspend(s_start, 30);
        }
        else
        {
            subscription.Cancel(s_start);
        }

        var output = await CustomerChangesAsync(subscription, PriceOf(9_000).PublicId);

        Assert.Equal(SubscriptionChangeMessages.SubscriptionClosed, Assert.Single(output.Errors));
    }

    [UnitFact]
    public async Task GivenASuspendedSeller_WhenTheCustomerAsks_ThenNothingChanges()
    {
        var subscription = await SubscribeAsync(PriceOf(5_000));
        _seller.State = SellerState.Suspended;

        var output = await CustomerChangesAsync(subscription, PriceOf(9_000).PublicId);

        Assert.Equal(AppMessages.SellerSuspended, Assert.Single(output.Errors));
    }

    [UnitFact]
    public async Task GivenTheSellersApp_WhenItAddsSeats_ThenTheyAreChargedAndApplied()
    {
        var subscription = await SubscribeAsync(PriceOf(1_000, perSeat: true), quantity: 2);
        Halfway();

        var output = await AppChangesAsync(subscription.PublicId, null, 4);

        Assert.True(output.Success);
        Assert.Equal(4, subscription.Quantity);
        Assert.Equal(1_000, Assert.Single(_bills.Query()).Total);
    }

    [UnitFact]
    public async Task GivenAnotherSellersSubscription_WhenTheAppAsks_ThenItIsAsIfItDidNotExist()
    {
        var other = Seller.Create("Beta", "BR", s_start);
        var theirs = Integration.Create(other, "Their app", _person, s_start);
        await _integrations.CreateAsync(theirs, Ct);
        var subscription = await SubscribeAsync(PriceOf(5_000));

        var output = await new ChangeAppSubscriptionCommandHandler(new AppAccess(_integrations), Changes())
            .HandleAsync(new ChangeAppSubscriptionCommand
            {
                SubscriptionId = subscription.PublicId,
                IntegrationId = theirs.PublicId,
                Quantity = 1
            }, Ct);

        Assert.Equal(SubscriptionChangeMessages.SubscriptionNotFound, Assert.Single(output.Errors));
    }

    [UnitFact]
    public async Task GivenADeletedApp_WhenItAsks_ThenItsKeyIsRefused()
    {
        var subscription = await SubscribeAsync(PriceOf(5_000));
        _app.Delete(_person, s_start);

        var output = await AppChangesAsync(subscription.PublicId, null, 1);

        Assert.Equal(AppMessages.KeyRefused, Assert.Single(output.Errors));
    }

    [UnitFact]
    public async Task GivenACoupon_WhenTheAppSetsIt_ThenItReplacesAnyOtherFromTheNextBillAndCountsAUse()
    {
        var subscription = await SubscribeAsync(PriceOf(5_000));
        var first = CouponOf("FIRST");
        await AppSetsCouponAsync(subscription, "first");
        var second = CouponOf("SECOND", 20m);

        var output = await AppSetsCouponAsync(subscription, " second ");

        Assert.Equal(SubscriptionChangeMessages.CouponSet, Assert.Single(output.Messages));
        Assert.Same(second, subscription.Coupon);
        Assert.Equal((1, 1), (first.Uses, second.Uses));
        Assert.Equal(3, subscription.CouponPeriodsLeft);
        Assert.Equal("SECOND", output.Data!.Subscription!.CouponCode);
        Assert.Equal([EventTypes.SubscriptionUpdated, EventTypes.SubscriptionUpdated], _events.Types);
    }

    [UnitFact]
    public async Task GivenTheSameCoupon_WhenSetAgain_ThenItsPeriodsAreNotRenewed()
    {
        var subscription = await SubscribeAsync(PriceOf(5_000));
        var coupon = CouponOf("FIRST");
        await AppSetsCouponAsync(subscription, "FIRST");
        subscription.BillNextPeriod();

        await AppSetsCouponAsync(subscription, "FIRST");

        Assert.Equal(2, subscription.CouponPeriodsLeft);
        Assert.Equal(1, coupon.Uses);
    }

    [UnitFact]
    public async Task GivenACouponThatCannotApply_WhenTheAppSetsIt_ThenItSaysWhy()
    {
        var subscription = await SubscribeAsync(PriceOf(5_000, usd: 1_000));
        CouponOf("DOLLARS", percent: null, amount: 100, currency: "USD");
        CouponOf("GONE").Archive(_person, s_start);

        Assert.Equal(CheckoutMessages.CouponUnknown, Assert.Single((await AppSetsCouponAsync(subscription, "NOPE")).Errors));
        Assert.Equal(CheckoutMessages.CouponArchived, Assert.Single((await AppSetsCouponAsync(subscription, "GONE")).Errors));
        Assert.Equal(SubscriptionChangeMessages.CouponCurrency,
            Assert.Single((await AppSetsCouponAsync(subscription, "DOLLARS")).Errors));
        Assert.Equal(SubscriptionChangeMessages.CouponRequired,
            Assert.Single((await AppSetsCouponAsync(subscription, " ")).Errors));
        Assert.Null(subscription.Coupon);
    }

    [UnitFact]
    public async Task GivenACoupon_WhenTheAppRemovesIt_ThenTheSubscriptionHasNone()
    {
        var subscription = await SubscribeAsync(PriceOf(5_000));
        CouponOf("FIRST");
        await AppSetsCouponAsync(subscription, "FIRST");

        var output = await new RemoveAppSubscriptionCouponCommandHandler(new AppAccess(_integrations), Changes())
            .HandleAsync(new RemoveAppSubscriptionCouponCommand
            {
                SubscriptionId = subscription.PublicId,
                IntegrationId = _app.PublicId
            }, Ct);

        Assert.Equal(SubscriptionChangeMessages.CouponRemoved, Assert.Single(output.Messages));
        Assert.Null(subscription.Coupon);
    }

    [UnitFact]
    public async Task GivenAnAdmin_WhenTheyChangeSeatsAndCoupon_ThenBothApply()
    {
        var subscription = await SubscribeAsync(PriceOf(1_000, perSeat: true), quantity: 2);
        var coupon = CouponOf("TEAM");
        Halfway();

        var output = await MemberChangesAsync(subscription, MemberRole.Admin,
            new ChangeSellerSubscriptionCommand { Quantity = 3, CouponCode = "TEAM" });

        Assert.True(output.Success);
        Assert.Equal(3, subscription.Quantity);
        Assert.Same(coupon, subscription.Coupon);
        Assert.Equal(500, Assert.Single(_bills.Query()).Total);
        // UC-44 step 1 (FR-RP-04): one entry for the request, naming the bill it charged.
        var entry = Assert.Single(_seller.Changes, x => x.RecordKind == ChangeRecordKind.Subscription);
        Assert.Contains("\"quantity\":2", entry.Before);
        Assert.Contains("\"quantity\":3", entry.After);
        Assert.Contains($"\"bill\":\"{output.Data!.Bill!.Id}\"", entry.After);
    }

    [UnitFact]
    public async Task GivenAnInvalidCoupon_WhenAnAdminAlsoAddsSeats_ThenNothingIsChargedOrChanged()
    {
        var subscription = await SubscribeAsync(PriceOf(1_000, perSeat: true), quantity: 2);
        Halfway();

        var output = await MemberChangesAsync(subscription, MemberRole.Owner,
            new ChangeSellerSubscriptionCommand { Quantity = 3, CouponCode = "NOPE" });

        Assert.Equal(CheckoutMessages.CouponUnknown, Assert.Single(output.Errors));
        Assert.Equal(2, subscription.Quantity);
        Assert.Empty(Gateway.Calls);
        Assert.DoesNotContain(_seller.Changes, x => x.RecordKind == ChangeRecordKind.Subscription);
    }

    [UnitFact]
    public async Task GivenAnOwner_WhenTheyRemoveTheCoupon_ThenTheSubscriptionHasNone()
    {
        var subscription = await SubscribeAsync(PriceOf(5_000));
        CouponOf("FIRST");
        await AppSetsCouponAsync(subscription, "FIRST");

        var output = await MemberChangesAsync(subscription, MemberRole.Owner,
            new ChangeSellerSubscriptionCommand { RemoveCoupon = true });

        Assert.True(output.Success);
        Assert.Null(subscription.Coupon);
    }

    [UnitFact]
    public async Task GivenAViewer_WhenTheyTryAChange_ThenTheirRoleForbidsIt()
    {
        var subscription = await SubscribeAsync(PriceOf(5_000));

        var output = await MemberChangesAsync(subscription, MemberRole.Viewer,
            new ChangeSellerSubscriptionCommand { PriceId = PriceOf(9_000).PublicId });

        Assert.Equal(SellerAccessMessages.RoleForbids, Assert.Single(output.Errors));
        Assert.Empty(Gateway.Calls);
    }
}
