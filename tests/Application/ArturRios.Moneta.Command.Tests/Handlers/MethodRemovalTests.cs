using ArturRios.Billing.Gateway;
using ArturRios.Billing.Testing;
using ArturRios.Moneta.Command.Handlers;
using ArturRios.Moneta.Command.Input;
using ArturRios.Moneta.Command.Jobs;
using ArturRios.Moneta.Command.Output;
using ArturRios.Moneta.Command.Tests.Support;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Shared.Messages;
using ArturRios.Output;
using ArturRios.Util.Test.Attributes;
using ArturRios.Util.Test.Mock;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace ArturRios.Moneta.Command.Tests.Handlers;

/// <summary>UC-32: a customer removes a saved method, or its company reports it removed (FR-PA-12, FR-PM-07, FR-PM-09).</summary>
public class MethodRemovalTests
{
    private static readonly DateTimeOffset s_start = new(2027, 3, 1, 12, 0, 0, TimeSpan.Zero);

    private readonly FakeTimeProvider _clock = new(s_start.AddDays(10));
    private readonly AsyncFakeRepository<MethodSetup, long> _setups = new();
    private readonly AsyncFakeRepository<PaymentMethod, long> _methods = new();
    private readonly AsyncFakeRepository<Subscription, long> _subscriptions = new();
    private readonly AsyncFakeRepository<PaymentOrderEntry, long> _orders = new();
    private readonly AccountGateways _gateways = new();
    private readonly Guid _person = Guid.NewGuid();
    private readonly Seller _seller;
    private readonly PaymentAccount _account;
    private readonly Customer _customer;
    private long _nextId;

    public MethodRemovalTests()
    {
        _seller = Seller.Create("Alpha", "BR", s_start.AddYears(-1));
        _account = PaymentAccount.Connect(_seller, "stripe", "creds", 1, new Dictionary<string, string>(),
            [PaymentMethodKind.Card], ["BRL"], _person, s_start);
        _account.Id = 1;
        _customer = Customer.Create(_seller, "ada@example.com", "Ada", "BR", null, s_start);
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private FakePaymentGateway Company => _gateways.For(_account);

    private MethodRemovals Removals() => new(_methods, _subscriptions, _gateways, new TestTransactions(), _clock);

    private async Task<Subscription> SubscriptionAsync(PaymentMethod? defaultMethod, PaymentMethod? backup = null)
    {
        var product = Product.Create(_seller, "Pro", null, ProductKind.Plan, _person, s_start);
        var price = Price.Create(product, new PriceTerms(5_000, null, PriceInterval.Monthly, null, false), _person,
            s_start);
        var checkout = Checkout.Open(Integration.Create(_seller, "App", _person, s_start), new CheckoutTerms(price, 1,
            null, null, "ada@example.com", null, new Dictionary<string, string>(), "https://app.example.com/ok",
            "https://app.example.com/back", s_start.AddHours(2)), s_start);
        checkout.SetCustomerDetails("ada@example.com", "Ada", "BR", null);
        var subscription = Subscription.Start(checkout, _customer, null, false, s_start);
        subscription.Id = ++_nextId;
        subscription.UseMethods(defaultMethod, backup);
        await _subscriptions.CreateAsync(subscription, Ct);

        return subscription;
    }

    private PaymentMethod Card(Customer? customer = null)
    {
        var method = PaymentMethod.Card(customer ?? _customer, _account, $"pm_{Guid.NewGuid():N}", "cus_1", "visa",
            "4242", 12, 2030, "BR", s_start);
        method.Id = ++_nextId;
        _methods.CreateAsync(method).GetAwaiter().GetResult();

        return method;
    }

    private Task<DataOutput<RemovedMethodCommandOutput?>> RemoveAsync(PaymentMethod method, Customer? customer = null) =>
        new RemovePaymentMethodCommandHandler(Removals()).HandleAsync(new RemovePaymentMethodCommand
        {
            CustomerId = (customer ?? _customer).PublicId,
            MethodId = method.PublicId
        }, Ct);

    private GatewayEvent Event(GatewayEventTypes type, string objectId) =>
        new($"evt_{Guid.NewGuid():N}", type, objectId, _clock.GetUtcNow(), null);

    private int RemovalCalls(PaymentMethod method) =>
        Company.Calls.Count(x => x.Operation == GatewayOperations.RemoveSavedMethod && Equals(x.Request, method.Token));

    [UnitFact]
    public async Task GivenTheDefaultOfOneAndTheBackupOfAnother_WhenTheCustomerRemovesIt_ThenEachKeepsItsOtherCard()
    {
        var removed = Card();
        var other = Card();
        var first = await SubscriptionAsync(removed, other);
        var second = await SubscriptionAsync(other, removed);

        var output = await RemoveAsync(removed);

        Assert.Equal(PaymentMethodMessages.MethodRemoved, output.Messages.Single());
        Assert.Equal(removed.PublicId, output.Data!.Method.Id);
        Assert.Equal((other.Id, (long?)null), (first.DefaultMethodId!.Value, first.BackupMethodId));
        Assert.Equal((other.Id, (long?)null), (second.DefaultMethodId!.Value, second.BackupMethodId));
        Assert.Equal((SavedMethodState.Removed, false), (removed.State, removed.RemovalDue));
        Assert.Equal(1, RemovalCalls(removed));
    }

    [UnitFact]
    public async Task GivenTheDefaultAlone_WhenTheCustomerRemovesIt_ThenTheSubscriptionHasNoMethodLeft()
    {
        var removed = Card();
        var subscription = await SubscriptionAsync(removed);

        await RemoveAsync(removed);

        Assert.Equal(((long?)null, (long?)null), (subscription.DefaultMethodId, subscription.BackupMethodId));
    }

    [UnitFact]
    public async Task GivenTheCompanyCannotBeReached_WhenTheCustomerRemovesACard_ThenMonetaStopsUsingItAndTriesAgainLater()
    {
        var removed = Card();
        var subscription = await SubscriptionAsync(removed);
        Company.Script(GatewayOperations.RemoveSavedMethod, GatewayResult<bool>.Unavailable("down"));

        var output = await RemoveAsync(removed);

        Assert.Equal(PaymentMethodMessages.MethodRemoved, output.Messages.Single());
        Assert.Equal((SavedMethodState.Removed, true, _clock.GetUtcNow()),
            (removed.State, removed.RemovalDue, removed.RemovalTriedAt));
        Assert.Null(subscription.DefaultMethodId);
    }

    [UnitFact]
    public async Task GivenNoGatewayForItsAccount_WhenTheCustomerRemovesACard_ThenItsRemovalAtTheCompanyStaysDue()
    {
        var removed = Card();
        _gateways.Broken.Add(_account.Id);

        await RemoveAsync(removed);

        Assert.Equal((SavedMethodState.Removed, true), (removed.State, removed.RemovalDue));
    }

    [UnitFact]
    public async Task GivenAnotherCustomersCard_WhenTheCustomerRemovesIt_ThenItIsNotFoundAndNothingChanges()
    {
        var stranger = Customer.Create(_seller, "bob@example.com", "Bob", "BR", null, s_start);
        var theirs = Card(stranger);

        var output = await RemoveAsync(theirs);

        Assert.Equal(PaymentMethodMessages.MethodNotFound, output.Errors.Single());
        Assert.Equal(SavedMethodState.Usable, theirs.State);
        Assert.Empty(Company.Calls);
    }

    [UnitFact]
    public async Task GivenARemovedCard_WhenTheCustomerRemovesItAgain_ThenItIsNotFound()
    {
        var removed = Card();
        await RemoveAsync(removed);

        var output = await RemoveAsync(removed);

        Assert.Equal(PaymentMethodMessages.MethodNotFound, output.Errors.Single());
        Assert.Equal(1, RemovalCalls(removed));
    }

    [UnitFact]
    public async Task GivenRemovalsStillDue_WhenTheJobRuns_ThenTheCompanyRemovesThoseNotTriedRecently()
    {
        var waited = Card();
        var recent = Card();
        Company.Script(GatewayOperations.RemoveSavedMethod, GatewayResult<bool>.Unavailable("down"));
        await RemoveAsync(waited);
        _clock.Advance(RemoveSavedMethodsJob.RetryDelay);
        Company.Script(GatewayOperations.RemoveSavedMethod, GatewayResult<bool>.Unavailable("down"));
        await RemoveAsync(recent);

        await new RemoveSavedMethodsJob(Removals(), _clock, NullLogger<RemoveSavedMethodsJob>.Instance).RunAsync(Ct);

        Assert.Equal((false, true), (waited.RemovalDue, recent.RemovalDue));
        Assert.Equal((2, 1), (RemovalCalls(waited), RemovalCalls(recent)));
    }

    [UnitFact]
    public async Task GivenTheCompanyStillCannotBeReached_WhenTheJobRuns_ThenTheRemovalWaitsForItsNextTurn()
    {
        var removed = Card();
        Company.Script(GatewayOperations.RemoveSavedMethod, GatewayResult<bool>.Unavailable("down"));
        await RemoveAsync(removed);
        _clock.Advance(RemoveSavedMethodsJob.RetryDelay);
        Company.Script(GatewayOperations.RemoveSavedMethod, GatewayResult<bool>.Unavailable("down"));

        await new RemoveSavedMethodsJob(Removals(), _clock, NullLogger<RemoveSavedMethodsJob>.Instance).RunAsync(Ct);

        Assert.Equal((true, _clock.GetUtcNow()), (removed.RemovalDue, removed.RemovalTriedAt));
    }

    [UnitFact]
    public async Task GivenTheCompanyReportsADefaultRemoved_WhenItsNotificationArrives_ThenItIsUnusableAndTheBackupIsTheDefault()
    {
        var revoked = Card();
        var backup = Card();
        var subscription = await SubscriptionAsync(revoked, backup);

        var applied = await Removals().ApplyAsync(_account, Event(GatewayEventTypes.MethodRemoved, revoked.Token), Ct);

        Assert.Equal(EventApplication.Applied, applied);
        Assert.Equal(SavedMethodState.Unusable, revoked.State);
        Assert.Equal((backup.Id, (long?)null), (subscription.DefaultMethodId!.Value, subscription.BackupMethodId));
        Assert.Empty(Company.Calls);
    }

    [UnitFact]
    public async Task GivenACardRemovedWhileTheCompanyWasDown_WhenItsRemovalNotificationArrives_ThenNothingIsDue()
    {
        var removed = Card();
        Company.Script(GatewayOperations.RemoveSavedMethod, GatewayResult<bool>.Unavailable("down"));
        await RemoveAsync(removed);

        var applied = await Removals().ApplyAsync(_account, Event(GatewayEventTypes.MethodRemoved, removed.Token), Ct);

        Assert.Equal(EventApplication.Applied, applied);
        Assert.Equal((SavedMethodState.Removed, false), (removed.State, removed.RemovalDue));
    }

    [UnitFact]
    public async Task GivenAnotherAccountOrEvent_WhenANotificationArrives_ThenItIsNotTheRemovalsToApply()
    {
        var card = Card();
        var other = PaymentAccount.Connect(_seller, "stripe", "creds", 1, new Dictionary<string, string>(),
            [PaymentMethodKind.Card], ["BRL"], _person, s_start);
        other.Id = 99;

        var elsewhere = await Removals().ApplyAsync(other, Event(GatewayEventTypes.MethodRemoved, card.Token), Ct);
        var unknown = await Removals().ApplyAsync(_account, Event(GatewayEventTypes.MethodRemoved, "pm_unknown"), Ct);
        var updated = await Removals().ApplyAsync(_account, Event(GatewayEventTypes.MethodUpdated, card.Token), Ct);

        Assert.Equal(((EventApplication?)null, (EventApplication?)null, (EventApplication?)null),
            (elsewhere, unknown, updated));
        Assert.Equal(SavedMethodState.Usable, card.State);
    }

    [UnitFact]
    public async Task GivenARemovedCard_WhenTheCustomerChoosesIt_ThenItIsNotFound()
    {
        var removed = Card();
        var subscription = await SubscriptionAsync(null);
        await RemoveAsync(removed);
        var setups = new MethodSetups(_setups, _methods, _subscriptions, _orders, _gateways, new TestTransactions(),
            _clock);

        var output = await new ChooseSubscriptionMethodsCommandHandler(setups).HandleAsync(
            new ChooseSubscriptionMethodsCommand
            {
                CustomerId = _customer.PublicId,
                SubscriptionId = subscription.PublicId,
                DefaultMethodId = removed.PublicId
            }, Ct);

        Assert.Equal(PaymentMethodMessages.MethodNotFound, output.Errors.Single());
    }

    [UnitFact]
    public async Task GivenTheRemovalCannotBeSaved_WhenTheCustomerRemovesACard_ThenTheCompanyIsNotAskedAndTheyAreToldToRetry()
    {
        var card = Card();
        var removals = new MethodRemovals(_methods, _subscriptions, _gateways, new FailedTransactions(), _clock);

        var output = await new RemovePaymentMethodCommandHandler(removals).HandleAsync(new RemovePaymentMethodCommand
        {
            CustomerId = _customer.PublicId,
            MethodId = card.PublicId
        }, Ct);
        var revoked = Card();
        var applied = await removals.ApplyAsync(_account, Event(GatewayEventTypes.MethodRemoved, revoked.Token), Ct);

        Assert.Equal(PaymentMethodMessages.RemovalFailed, output.Errors.Single());
        Assert.Equal(EventApplication.Later, applied);
        Assert.Empty(Company.Calls);
    }
}
