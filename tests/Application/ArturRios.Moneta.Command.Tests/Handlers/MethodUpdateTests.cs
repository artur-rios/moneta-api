using ArturRios.Billing.Gateway;
using ArturRios.Billing.Testing;
using ArturRios.Moneta.Command.Handlers;
using ArturRios.Moneta.Command.Tests.Support;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Shared.Data;
using ArturRios.Util.Test.Attributes;
using ArturRios.Util.Test.Mock;
using Microsoft.Extensions.Time.Testing;

namespace ArturRios.Moneta.Command.Tests.Handlers;

/// <summary>UC-31 AF-11: the company reports a saved card updated, and Moneta reads it there (FR-PM-11).</summary>
public class MethodUpdateTests
{
    private static readonly DateTimeOffset s_start = new(2027, 3, 1, 12, 0, 0, TimeSpan.Zero);

    private readonly FakeTimeProvider _clock = new(s_start.AddDays(10));
    private readonly AsyncFakeRepository<PaymentMethod, long> _methods = new();
    private readonly AsyncFakeRepository<Subscription, long> _subscriptions = new();
    private readonly AccountGateways _gateways = new();
    private readonly Guid _person = Guid.NewGuid();
    private readonly Seller _seller;
    private readonly PaymentAccount _account;
    private readonly Customer _customer;
    private long _nextId;

    public MethodUpdateTests()
    {
        _seller = Seller.Create("Alpha", "BR", s_start.AddYears(-1));
        _account = PaymentAccount.Connect(_seller, "stripe", "creds", 1, new Dictionary<string, string>(),
            [PaymentMethodKind.Card], ["BRL"], _person, s_start);
        _account.Id = 1;
        _customer = Customer.Create(_seller, "ada@example.com", "Ada", "BR", null, s_start);
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private FakePaymentGateway Company => _gateways.For(_account);

    private MethodUpdates Updates(ITransactions? transactions = null) => new(_methods, _gateways,
        new MethodRemovals(_methods, _subscriptions, _gateways, transactions ?? new TestTransactions(), _clock));

    private PaymentMethod Card()
    {
        var method = PaymentMethod.Card(_customer, _account, $"pm_{Guid.NewGuid():N}", "cus_1", "visa", "4242", 12,
            2027, "BR", s_start);
        method.Id = ++_nextId;
        _methods.CreateAsync(method).GetAwaiter().GetResult();

        return method;
    }

    private async Task<Subscription> SubscriptionAsync(PaymentMethod defaultMethod, PaymentMethod? backup = null)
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

    private GatewayEvent Event(GatewayEventTypes type, string objectId) =>
        new($"evt_{Guid.NewGuid():N}", type, objectId, _clock.GetUtcNow(), null);

    private void CompanyUpdates(PaymentMethod card) => Company.HoldSavedMethod(new SavedMethod
    {
        Token = card.Token,
        CustomerToken = "cus_1",
        Brand = "visa",
        Last4 = "1881",
        ExpiryMonth = 3,
        ExpiryYear = 2031,
        IssuerCountry = "BR"
    });

    [UnitFact]
    public async Task GivenTheCompanyUpdatedASavedCard_WhenItsNotificationArrives_ThenTheCardHasItsNewNumberAndExpiry()
    {
        var card = Card();
        CompanyUpdates(card);

        var applied = await Updates().ApplyAsync(_account, Event(GatewayEventTypes.MethodUpdated, card.Token), Ct);

        Assert.Equal(EventApplication.Applied, applied);
        Assert.Equal(("1881", "2031-03", SavedMethodState.Usable), (card.CardLast4, card.CardExpiry, card.State));
    }

    [UnitFact]
    public async Task GivenTheCompanyNoLongerHoldsTheCard_WhenItsUpdateArrives_ThenItIsUnusableAndTheBackupIsTheDefault()
    {
        var card = Card();
        var backup = Card();
        CompanyUpdates(backup);
        var subscription = await SubscriptionAsync(card, backup);

        var applied = await Updates().ApplyAsync(_account, Event(GatewayEventTypes.MethodUpdated, card.Token), Ct);

        Assert.Equal(EventApplication.Applied, applied);
        Assert.Equal(("4242", SavedMethodState.Unusable), (card.CardLast4, card.State));
        Assert.Equal((backup.Id, (long?)null), (subscription.DefaultMethodId!.Value, subscription.BackupMethodId));
    }

    [UnitFact]
    public async Task GivenTheCompanyCannotBeReached_WhenAnUpdateArrives_ThenItIsAppliedLaterAndTheCardIsUnchanged()
    {
        var card = Card();
        Company.Script(GatewayOperations.GetSavedMethod, GatewayResult<SavedMethod>.Unavailable("down"));
        var broken = Card();
        _gateways.Broken.Add(_account.Id);

        var down = await Updates().ApplyAsync(_account, Event(GatewayEventTypes.MethodUpdated, broken.Token), Ct);
        _gateways.Broken.Clear();
        var unavailable = await Updates().ApplyAsync(_account, Event(GatewayEventTypes.MethodUpdated, card.Token), Ct);

        Assert.Equal((EventApplication.Later, EventApplication.Later), (down, unavailable));
        Assert.Equal(("4242", "2027-12", SavedMethodState.Usable), (card.CardLast4, card.CardExpiry, card.State));
    }

    [UnitFact]
    public async Task GivenTheCardCannotBeMarkedUnusable_WhenTheCompanyNoLongerHoldsIt_ThenItIsAppliedLater()
    {
        var card = Card();
        Company.Script(GatewayOperations.GetSavedMethod, GatewayResult<SavedMethod>.Declined("resource_missing"));

        var applied = await Updates(new FailedTransactions())
            .ApplyAsync(_account, Event(GatewayEventTypes.MethodUpdated, card.Token), Ct);

        Assert.Equal(EventApplication.Later, applied);
    }

    [UnitFact]
    public async Task GivenARemovedOrUnusableCard_WhenItsUpdateArrives_ThenItIsAppliedWithNoCallToTheCompany()
    {
        var removed = Card();
        removed.Remove(s_start);
        var unusable = Card();
        unusable.MarkUnusable();

        var first = await Updates().ApplyAsync(_account, Event(GatewayEventTypes.MethodUpdated, removed.Token), Ct);
        var second = await Updates().ApplyAsync(_account, Event(GatewayEventTypes.MethodUpdated, unusable.Token), Ct);

        Assert.Equal((EventApplication.Applied, EventApplication.Applied), (first, second));
        Assert.Empty(Company.Calls);
    }

    [UnitFact]
    public async Task GivenAnotherAccountOrEvent_WhenANotificationArrives_ThenItIsNotTheUpdatesToApply()
    {
        var card = Card();
        var other = PaymentAccount.Connect(_seller, "stripe", "creds", 1, new Dictionary<string, string>(),
            [PaymentMethodKind.Card], ["BRL"], _person, s_start);
        other.Id = 99;

        var elsewhere = await Updates().ApplyAsync(other, Event(GatewayEventTypes.MethodUpdated, card.Token), Ct);
        var unknown = await Updates().ApplyAsync(_account, Event(GatewayEventTypes.MethodUpdated, "pm_unknown"), Ct);
        var removed = await Updates().ApplyAsync(_account, Event(GatewayEventTypes.MethodRemoved, card.Token), Ct);

        Assert.Equal(((EventApplication?)null, (EventApplication?)null, (EventApplication?)null),
            (elsewhere, unknown, removed));
        Assert.Empty(Company.Calls);
    }
}
