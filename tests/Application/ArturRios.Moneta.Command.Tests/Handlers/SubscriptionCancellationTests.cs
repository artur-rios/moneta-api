using ArturRios.Billing.Testing;
using ArturRios.Moneta.Command.Handlers;
using ArturRios.Moneta.Command.Input;
using ArturRios.Moneta.Command.Output;
using ArturRios.Moneta.Command.Tests.Support;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Shared.Apps;
using ArturRios.Moneta.Shared.Messages;
using ArturRios.Moneta.Shared.Sellers;
using ArturRios.Output;
using ArturRios.Util.Test.Attributes;
using ArturRios.Util.Test.Mock;
using Microsoft.Extensions.Time.Testing;

namespace ArturRios.Moneta.Command.Tests.Handlers;

/// <summary>UC-29: the customer, the seller's app or a member cancels a subscription, or undoes its cancellation.</summary>
public class SubscriptionCancellationTests
{
    private static readonly DateTimeOffset s_start = new(2027, 3, 1, 12, 0, 0, TimeSpan.Zero);
    private readonly FakeTimeProvider _clock = new(s_start.AddDays(10));
    private readonly AsyncFakeRepository<Subscription, long> _subscriptions = new();
    private readonly AsyncFakeRepository<Bill, long> _bills = new();
    private readonly AsyncFakeRepository<Payment, long> _payments = new();
    private readonly AsyncFakeRepository<OutgoingEmail, long> _emails = new();
    private readonly AsyncFakeRepository<Integration, long> _integrations = new();
    private readonly AsyncFakeRepository<Member, long> _members = new();
    private readonly AsyncFakeRepository<FormerMember, long> _formerMembers = new();
    private readonly AccountGateways _gateways = new();
    private readonly RecordingEvents _events = new();
    private readonly RecordingOutbox _outbox = new();
    private readonly Guid _person = Guid.NewGuid();
    private readonly Seller _seller;
    private readonly Price _price;
    private readonly PaymentAccount _account;
    private readonly Customer _customer;
    private readonly Integration _app;

    public SubscriptionCancellationTests()
    {
        _seller = Seller.Create("Alpha", "BR", s_start.AddYears(-1));
        var product = Product.Create(_seller, "Pro", null, ProductKind.Plan, _person, s_start);
        _price = Price.Create(product, new PriceTerms(5_000, null, PriceInterval.Monthly, null, false), _person,
            s_start);
        _account = PaymentAccount.Connect(_seller, "stripe", "creds", 1, new Dictionary<string, string>(),
            [PaymentMethodKind.Card], ["BRL"], _person, s_start);
        _customer = Customer.Create(_seller, "ada@example.com", "Ada", "BR", null, s_start);
        _app = Integration.Create(_seller, "App", _person, s_start);
        _integrations.CreateAsync(_app).GetAwaiter().GetResult();
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private SubscriptionChanges Changes() => new(_subscriptions, _bills, _payments,
        new AsyncFakeRepository<Price, long>(), new AsyncFakeRepository<Coupon, long>(), _gateways, _events,
        new TestTransactions(), _clock);

    private SubscriptionCancellations Cancellations() => new(new Renewals(_subscriptions, _bills, _payments, _emails,
        _gateways, _events, _outbox, new TestLinks(), new TestTransactions(), _clock, Changes()), _subscriptions,
        _events, new TestTransactions(), _clock);

    private SubscriptionHistory History() => new(_subscriptions, _clock);

    private async Task<Subscription> SubscribeAsync(Customer? customer = null)
    {
        var checkout = Checkout.Open(_app, new CheckoutTerms(_price, 1, null, null, "ada@example.com", null,
            new Dictionary<string, string>(), "https://app.example.com/ok", "https://app.example.com/back",
            s_start.AddHours(2)), s_start);
        checkout.SetCustomerDetails("ada@example.com", "Ada", "BR", null);
        var method = PaymentMethod.Card(customer ?? _customer, _account, "pm_1", "cus_1", "visa", "4242", 12, 2030,
            "BR", s_start);
        var subscription = Subscription.Start(checkout, customer ?? _customer, method, false, s_start);
        subscription.UseMethods(method, null);
        await _subscriptions.CreateAsync(subscription, Ct);

        return subscription;
    }

    /// <summary>An open bill of the subscription, with a payment in <paramref name="state" />.</summary>
    private async Task<Bill> OpenBillAsync(Subscription subscription, PaymentState? state = null)
    {
        var bill = Bill.ForChange(subscription, subscription.PlanChange(
            Price.Create(_price.Product, new PriceTerms(9_000, null, PriceInterval.Monthly, null, false), _person,
                s_start), 1, _clock.GetUtcNow()), _clock.GetUtcNow());
        await _bills.CreateAsync(bill, Ct);

        if (state is not null)
        {
            await _payments.CreateAsync(Payment.Charge(bill, subscription.DefaultMethod!, 1, _clock.GetUtcNow()), Ct);
        }

        return bill;
    }

    private Task<DataOutput<SubscriptionChangeCommandOutput?>> CustomerCancelsAsync(Subscription subscription,
        CancelTiming timing = CancelTiming.AtPeriodEnd, Customer? customer = null) =>
        new CancelCustomerSubscriptionCommandHandler(Changes(), Cancellations()).HandleAsync(
            new CancelCustomerSubscriptionCommand
            {
                SubscriptionId = subscription.PublicId,
                CustomerId = (customer ?? _customer).PublicId,
                Timing = timing
            }, Ct);

    private Task<DataOutput<SubscriptionChangeCommandOutput?>> CustomerUndoesAsync(Subscription subscription) =>
        new UncancelCustomerSubscriptionCommandHandler(Changes(), Cancellations()).HandleAsync(
            new UncancelCustomerSubscriptionCommand
            {
                SubscriptionId = subscription.PublicId,
                CustomerId = _customer.PublicId
            }, Ct);

    private Task<DataOutput<SubscriptionChangeCommandOutput?>> MemberCancelsAsync(Subscription subscription,
        MemberRole role, CancelTiming timing)
    {
        _members.CreateAsync(Member.Create(_seller, _person, "Ada", "ada@example.com", role, s_start))
            .GetAwaiter().GetResult();

        return new CancelSellerSubscriptionCommandHandler(new SellerAccess(_members, _formerMembers), Changes(),
            Cancellations(), History()).HandleAsync(new CancelSellerSubscriptionCommand
            {
                SellerId = _seller.PublicId,
                SubscriptionId = subscription.PublicId,
                ActingIdentityId = _person,
                Timing = timing
            }, Ct);
    }

    [UnitFact]
    public async Task GivenAnActiveSubscription_WhenTheCustomerCancelsAtPeriodEnd_ThenItKeepsAccessUntilThen()
    {
        // Given
        var subscription = await SubscribeAsync();

        // When
        var output = await CustomerCancelsAsync(subscription);

        // Then
        Assert.Equal(SubscriptionChangeMessages.CancelsAtPeriodEnd, Assert.Single(output.Messages));
        Assert.True(subscription.CancelAtPeriodEnd);
        Assert.Equal(SubscriptionState.Active, subscription.State);
        Assert.True(output.Data!.Subscription!.CancelAtPeriodEnd);
        Assert.True(output.Data.Subscription.GivesAccess);
        Assert.Equal([EventTypes.SubscriptionUpdated], _events.Types);
        Assert.Empty(_outbox.Queued);
    }

    [UnitFact]
    public async Task GivenACancellationAtPeriodEnd_WhenAskedAgain_ThenNothingMoreHappens()
    {
        var subscription = await SubscribeAsync();
        await CustomerCancelsAsync(subscription);

        var output = await CustomerCancelsAsync(subscription);

        Assert.Equal(SubscriptionChangeMessages.CancelsAtPeriodEnd, Assert.Single(output.Messages));
        Assert.Single(_events.Types);
    }

    [UnitFact]
    public async Task GivenAnActiveSubscription_WhenTheCustomerCancelsAtOnce_ThenItIsCanceledItsBillsVoidedAndTheyAreEmailed()
    {
        var subscription = await SubscribeAsync();
        var bill = await OpenBillAsync(subscription);

        var output = await CustomerCancelsAsync(subscription, CancelTiming.Immediately);

        Assert.Equal(SubscriptionChangeMessages.CanceledNow, Assert.Single(output.Messages));
        Assert.Equal(SubscriptionState.Canceled, subscription.State);
        Assert.Equal(_clock.GetUtcNow(), subscription.CanceledAt);
        Assert.Equal(BillState.Void, bill.State);
        Assert.False(output.Data!.Subscription!.GivesAccess);
        Assert.Equal([EventTypes.SubscriptionCanceled], _events.Types);
        Assert.Single(_outbox.Queued);
    }

    [UnitFact]
    public async Task GivenAPaymentBeingSettled_WhenCanceledAtOnce_ThenItWaitsForThePaymentAndSaysSo()
    {
        var subscription = await SubscribeAsync();
        await OpenBillAsync(subscription, PaymentState.Pending);

        var output = await CustomerCancelsAsync(subscription, CancelTiming.Immediately);

        Assert.Equal(SubscriptionChangeMessages.PaymentSettling, Assert.Single(output.Errors));
        Assert.Equal(SubscriptionState.Active, subscription.State);
    }

    [UnitFact]
    public async Task GivenASuspendedSubscription_WhenCanceled_ThenItIsCanceledAtOnceWhateverTheTiming()
    {
        var subscription = await SubscribeAsync();
        subscription.Suspend(_clock.GetUtcNow(), 30);

        var output = await CustomerCancelsAsync(subscription);

        Assert.Equal(SubscriptionChangeMessages.CanceledNow, Assert.Single(output.Messages));
        Assert.Equal(SubscriptionState.Canceled, subscription.State);
    }

    [UnitFact]
    public async Task GivenACanceledSubscription_WhenCanceledOrUndone_ThenItIsRefused()
    {
        var subscription = await SubscribeAsync();
        subscription.Cancel(_clock.GetUtcNow());

        Assert.Equal(SubscriptionChangeMessages.AlreadyCanceled,
            Assert.Single((await CustomerCancelsAsync(subscription)).Errors));
        Assert.Equal(SubscriptionChangeMessages.AlreadyCanceled,
            Assert.Single((await CustomerUndoesAsync(subscription)).Errors));
    }

    [UnitFact]
    public async Task GivenACancellationAtPeriodEnd_WhenUndoneBeforeThen_ThenTheSubscriptionRenewsAgain()
    {
        var subscription = await SubscribeAsync();
        await CustomerCancelsAsync(subscription);

        var output = await CustomerUndoesAsync(subscription);

        Assert.Equal(SubscriptionChangeMessages.CancellationUndone, Assert.Single(output.Messages));
        Assert.False(subscription.CancelAtPeriodEnd);
        Assert.True(subscription.DueForRenewal(subscription.CurrentPeriodEnd));
        Assert.Equal([EventTypes.SubscriptionUpdated, EventTypes.SubscriptionUpdated], _events.Types);
    }

    [UnitFact]
    public async Task GivenNoCancellation_WhenUndone_ThenItIsRefused()
    {
        var subscription = await SubscribeAsync();

        var output = await CustomerUndoesAsync(subscription);

        Assert.Equal(SubscriptionChangeMessages.NothingToUndo, Assert.Single(output.Errors));
    }

    [UnitFact]
    public async Task GivenACancellationWhosePeriodEnded_WhenUndone_ThenItIsTooLate()
    {
        var subscription = await SubscribeAsync();
        await CustomerCancelsAsync(subscription);
        _clock.SetUtcNow(subscription.CurrentPeriodEnd);

        var output = await CustomerUndoesAsync(subscription);

        Assert.Equal(SubscriptionChangeMessages.NothingToUndo, Assert.Single(output.Errors));
        Assert.True(subscription.CancelAtPeriodEnd);
    }

    [UnitFact]
    public async Task GivenAnotherCustomersSubscription_WhenTheCustomerCancelsIt_ThenItIsAsIfItDidNotExist()
    {
        var other = Customer.Create(_seller, "bob@example.com", "Bob", "BR", null, s_start);
        var subscription = await SubscribeAsync(other);

        var output = await CustomerCancelsAsync(subscription, CancelTiming.Immediately);

        Assert.Equal(SubscriptionChangeMessages.SubscriptionNotFound, Assert.Single(output.Errors));
        Assert.Equal(SubscriptionState.Active, subscription.State);
    }

    [UnitFact]
    public async Task GivenASuspendedSeller_WhenTheCustomerCancels_ThenLeavingIsStillAllowed()
    {
        var subscription = await SubscribeAsync();
        _seller.State = SellerState.Suspended;

        var output = await CustomerCancelsAsync(subscription);

        Assert.True(output.Success);
        Assert.True(subscription.CancelAtPeriodEnd);
    }

    [UnitFact]
    public async Task GivenTheSellersApp_WhenItCancelsAtOnceAndUndoes_ThenEachAnswersWithTheSubscription()
    {
        var subscription = await SubscribeAsync();
        var undoable = await SubscribeAsync();

        var canceled = await new CancelAppSubscriptionCommandHandler(new AppAccess(_integrations), Changes(),
            Cancellations()).HandleAsync(new CancelAppSubscriptionCommand
            {
                SubscriptionId = subscription.PublicId,
                IntegrationId = _app.PublicId,
                Timing = CancelTiming.Immediately
            }, Ct);
        await new CancelAppSubscriptionCommandHandler(new AppAccess(_integrations), Changes(), Cancellations())
            .HandleAsync(new CancelAppSubscriptionCommand
            {
                SubscriptionId = undoable.PublicId,
                IntegrationId = _app.PublicId
            }, Ct);
        var undone = await new UncancelAppSubscriptionCommandHandler(new AppAccess(_integrations), Changes(),
            Cancellations()).HandleAsync(new UncancelAppSubscriptionCommand
            {
                SubscriptionId = undoable.PublicId,
                IntegrationId = _app.PublicId
            }, Ct);

        Assert.Equal(SubscriptionState.Canceled, canceled.Data!.Subscription!.State);
        Assert.False(undone.Data!.Subscription!.CancelAtPeriodEnd);
    }

    [UnitFact]
    public async Task GivenAnotherSellersApp_WhenItCancels_ThenItIsAsIfTheSubscriptionDidNotExist()
    {
        var theirs = Integration.Create(Seller.Create("Beta", "BR", s_start), "Their app", _person, s_start);
        await _integrations.CreateAsync(theirs, Ct);
        var subscription = await SubscribeAsync();

        var output = await new CancelAppSubscriptionCommandHandler(new AppAccess(_integrations), Changes(),
            Cancellations()).HandleAsync(new CancelAppSubscriptionCommand
            {
                SubscriptionId = subscription.PublicId,
                IntegrationId = theirs.PublicId,
                Timing = CancelTiming.Immediately
            }, Ct);

        Assert.Equal(SubscriptionChangeMessages.SubscriptionNotFound, Assert.Single(output.Errors));
    }

    [UnitFact]
    public async Task GivenAnAdmin_WhenTheyCancelASuspendedSubscription_ThenItIsCanceledAtOnce()
    {
        var subscription = await SubscribeAsync();
        subscription.Suspend(_clock.GetUtcNow(), 30);

        var output = await MemberCancelsAsync(subscription, MemberRole.Admin, CancelTiming.Immediately);

        Assert.True(output.Success);
        Assert.Equal(SubscriptionState.Canceled, subscription.State);
    }

    [UnitFact]
    public async Task GivenAnAdmin_WhenTheyCancelAtPeriodEndAndUndoIt_ThenTheChangeHistoryRecordsBoth()
    {
        // UC-44 step 1 (FR-RP-04).
        var subscription = await SubscribeAsync();

        await MemberCancelsAsync(subscription, MemberRole.Admin, CancelTiming.AtPeriodEnd);
        await new UncancelSellerSubscriptionCommandHandler(new SellerAccess(_members, _formerMembers), Changes(),
            Cancellations(), History()).HandleAsync(new UncancelSellerSubscriptionCommand
            {
                SellerId = _seller.PublicId,
                SubscriptionId = subscription.PublicId,
                ActingIdentityId = _person
            }, Ct);

        var entries = _seller.Changes.Where(x => x.RecordKind == ChangeRecordKind.Subscription).ToList();
        Assert.Equal(2, entries.Count);
        Assert.All(entries, x => Assert.Equal((_person, subscription.PublicId), (x.Actor, x.RecordId)));
        Assert.Contains("\"cancelAtPeriodEnd\":true", entries[0].After);
        Assert.Contains("\"cancelAtPeriodEnd\":false", entries[1].After);
    }

    [UnitFact]
    public async Task GivenACanceledSubscription_WhenAnAdminCancelsAgain_ThenNothingIsRecorded()
    {
        var subscription = await SubscribeAsync();
        await CustomerCancelsAsync(subscription, CancelTiming.Immediately);

        var output = await MemberCancelsAsync(subscription, MemberRole.Admin, CancelTiming.Immediately);

        Assert.False(output.Success);
        Assert.DoesNotContain(_seller.Changes, x => x.RecordKind == ChangeRecordKind.Subscription);
    }

    [UnitFact]
    public async Task GivenAViewer_WhenTheyCancel_ThenTheirRoleForbidsIt()
    {
        var subscription = await SubscribeAsync();

        var output = await MemberCancelsAsync(subscription, MemberRole.Viewer, CancelTiming.Immediately);

        Assert.Equal(SellerAccessMessages.RoleForbids, Assert.Single(output.Errors));
        Assert.Equal(SubscriptionState.Active, subscription.State);
    }

    [UnitFact]
    public async Task GivenAnOwner_WhenTheyUndoACancellation_ThenItIsUndone()
    {
        var subscription = await SubscribeAsync();
        await CustomerCancelsAsync(subscription);
        _members.CreateAsync(Member.Create(_seller, _person, "Ada", "ada@example.com", MemberRole.Owner, s_start))
            .GetAwaiter().GetResult();

        var output = await new UncancelSellerSubscriptionCommandHandler(new SellerAccess(_members, _formerMembers),
            Changes(), Cancellations(), History()).HandleAsync(new UncancelSellerSubscriptionCommand
            {
                SellerId = _seller.PublicId,
                SubscriptionId = subscription.PublicId,
                ActingIdentityId = _person
            }, Ct);

        Assert.True(output.Success);
        Assert.False(subscription.CancelAtPeriodEnd);
    }
}
