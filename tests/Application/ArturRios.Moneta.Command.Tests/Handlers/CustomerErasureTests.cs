using ArturRios.Billing.Gateway;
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

/// <summary>UC-41: an Owner or Admin deletes a customer's personal data, on their request (FR-CU-06 to FR-CU-08).</summary>
public class CustomerErasureTests
{
    private static readonly DateTimeOffset s_start = new(2027, 3, 1, 12, 0, 0, TimeSpan.Zero);
    private readonly FakeTimeProvider _clock = new(s_start.AddDays(10));
    private readonly AsyncFakeRepository<Customer, long> _customers = new();
    private readonly AsyncFakeRepository<Checkout, long> _checkouts = new();
    private readonly AsyncFakeRepository<Subscription, long> _subscriptions = new();
    private readonly AsyncFakeRepository<Bill, long> _bills = new();
    private readonly AsyncFakeRepository<Payment, long> _payments = new();
    private readonly AsyncFakeRepository<PaymentMethod, long> _methods = new();
    private readonly AsyncFakeRepository<OutgoingEmail, long> _emails = new();
    private readonly AsyncFakeRepository<Member, long> _members = new();
    private readonly AsyncFakeRepository<FormerMember, long> _formerMembers = new();
    private readonly AccountGateways _gateways = new();
    private readonly RecordingEvents _events = new();
    private readonly RecordingOutbox _outbox = new();
    private readonly Guid _admin = Guid.NewGuid();
    private readonly Seller _seller;
    private readonly Price _price;
    private readonly PaymentAccount _account;
    private readonly Customer _customer;
    private readonly Integration _app;
    private long _nextId;

    public CustomerErasureTests()
    {
        _seller = Seller.Create("Alpha", "BR", s_start.AddYears(-1));
        var product = Product.Create(_seller, "Pro", null, ProductKind.Plan, _admin, s_start);
        _price = Price.Create(product, new PriceTerms(5_000, null, PriceInterval.Monthly, null, false), _admin,
            s_start);
        _account = PaymentAccount.Connect(_seller, "stripe", "creds", 1, new Dictionary<string, string>(),
            [PaymentMethodKind.Card], ["BRL"], _admin, s_start);
        _account.Id = 1;
        _app = Integration.Create(_seller, "App", _admin, s_start);
        _customer = Customer.Create(_seller, "Ada@example.com", "Ada", "BR", "user-42", s_start, "52998224725");
        _customer.Id = ++_nextId;
        _customers.CreateAsync(_customer).GetAwaiter().GetResult();
        _members.CreateAsync(Member.Create(_seller, _admin, "Bea", "bea@example.com", MemberRole.Admin, s_start))
            .GetAwaiter().GetResult();
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private FakePaymentGateway Company => _gateways.For(_account);

    private SubscriptionChanges Changes() => new(_subscriptions, _bills, _payments,
        new AsyncFakeRepository<Price, long>(), new AsyncFakeRepository<Coupon, long>(), _gateways, _events,
        new TestTransactions(), _clock);

    private EraseSellerCustomerCommandHandler Handler() => new(new SellerAccess(_members, _formerMembers), _customers,
        _checkouts, _subscriptions, _methods, Changes(),
        new Renewals(_subscriptions, _bills, _payments, _emails, _gateways, _events, _outbox, new TestLinks(),
            new TestTransactions(), _clock, Changes()),
        new MethodRemovals(_methods, _subscriptions, _gateways, new TestTransactions(), _clock), _events,
        new TestTransactions(), _clock);

    private Task<DataOutput<ErasedCustomerCommandOutput?>> EraseAsync(Customer? customer = null,
        Guid? identity = null) =>
        Handler().HandleAsync(new EraseSellerCustomerCommand
        {
            SellerId = _seller.PublicId,
            ActingIdentityId = identity ?? _admin,
            CustomerId = (customer ?? _customer).PublicId
        }, Ct);

    private PaymentMethod Card()
    {
        var method = PaymentMethod.Card(_customer, _account, $"pm_{Guid.NewGuid():N}", "cus_1", "visa", "4242", 12,
            2030, "BR", s_start);
        method.Id = ++_nextId;
        _methods.CreateAsync(method).GetAwaiter().GetResult();

        return method;
    }

    private async Task<(Subscription Subscription, Checkout Checkout)> SubscribeAsync(PaymentMethod method)
    {
        var checkout = Checkout.Open(_app, new CheckoutTerms(_price, 1, null, null, "ada@example.com", "user-42",
            new Dictionary<string, string>(), "https://app.example.com/ok", "https://app.example.com/back",
            s_start.AddHours(2)), s_start);
        checkout.SetCustomerDetails("ada@example.com", "Ada", "BR", "52998224725");
        checkout.Id = ++_nextId;
        await _checkouts.CreateAsync(checkout, Ct);
        var subscription = Subscription.Start(checkout, _customer, method, false, s_start);
        subscription.Id = ++_nextId;
        subscription.UseMethods(method, null);
        await _subscriptions.CreateAsync(subscription, Ct);

        return (subscription, checkout);
    }

    private int RemovalCalls(PaymentMethod method) =>
        Company.Calls.Count(x => x.Operation == GatewayOperations.RemoveSavedMethod && Equals(x.Request, method.Token));

    [UnitFact]
    public async Task GivenASubscribedCustomer_WhenAnAdminErasesThem_ThenEverythingTheyAskedIsDoneAndAnnounced()
    {
        // Given
        var card = Card();
        var (subscription, checkout) = await SubscribeAsync(card);
        var anotherApp = Checkout.Open(_app, new CheckoutTerms(_price, 1, null, null, "ADA@example.com", null,
            new Dictionary<string, string>(), "https://app.example.com/ok", "https://app.example.com/back",
            s_start.AddHours(2)), s_start);
        await _checkouts.CreateAsync(anotherApp, Ct);

        // When (steps 1 to 5)
        var output = await EraseAsync();

        // Then
        Assert.Equal(SellerCustomerMessages.Erased, output.Messages.Single());
        Assert.Equal((SubscriptionState.Canceled, SavedMethodState.Removed, false),
            (subscription.State, card.State, card.RemovalDue));
        Assert.Equal(1, RemovalCalls(card));
        Assert.Equal(((string?)null, (string?)null, (string?)null, (string?)null, (DateTimeOffset?)_clock.GetUtcNow()),
            (_customer.Email, _customer.Name, _customer.TaxNumber, _customer.Reference, _customer.DeletedAt));
        Assert.All([checkout, anotherApp], x => Assert.Equal(((string?)null, (string?)null, (string?)null),
            (x.Email, x.CustomerName, x.Reference)));
        Assert.Equal(_customer.PublicId, output.Data!.Customer.Id);
        var (type, data) = _events.Recorded.Last();
        Assert.Equal(EventTypes.CustomerDeleted, type);
        var deleted = Assert.IsType<AppCustomerView>(data);
        Assert.Equal((_customer.PublicId, (string?)null, (DateTimeOffset?)_clock.GetUtcNow()),
            (deleted.Id, deleted.Email, deleted.DeletedAt));
        Assert.Contains(EventTypes.SubscriptionCanceled, _events.Types);
    }

    [UnitFact]
    public async Task GivenACompanyThatCannotBeReached_WhenTheCustomerIsErased_ThenTheMethodWaitsForItsRemovalThere()
    {
        // AF-03
        var card = Card();
        await SubscribeAsync(card);
        Company.Script(GatewayOperations.RemoveSavedMethod, GatewayResult<bool>.Unavailable("down"));

        var output = await EraseAsync();

        Assert.Equal(SellerCustomerMessages.Erased, output.Messages.Single());
        Assert.Equal((SavedMethodState.Removed, true), (card.State, card.RemovalDue));
        Assert.NotNull(_customer.DeletedAt);
    }

    [UnitFact]
    public async Task GivenAPaymentBeingConfirmed_WhenTheCustomerIsErased_ThenNothingOfThemIsErasedYet()
    {
        // Step 2 (FR-GW-16): the subscription cannot end before the payment settles.
        var card = Card();
        var (subscription, _) = await SubscribeAsync(card);
        var bill = Bill.ForChange(subscription, subscription.PlanChange(
            Price.Create(_price.Product, new PriceTerms(9_000, null, PriceInterval.Monthly, null, false), _admin,
                s_start), 1, _clock.GetUtcNow()), _clock.GetUtcNow());
        await _bills.CreateAsync(bill, Ct);
        await _payments.CreateAsync(Payment.Charge(bill, card, 1, _clock.GetUtcNow()), Ct);

        var output = await EraseAsync();

        Assert.Equal(SellerCustomerMessages.PaymentSettling, output.Errors.Single());
        Assert.Equal(("Ada@example.com", (DateTimeOffset?)null, SavedMethodState.Usable),
            (_customer.Email, _customer.DeletedAt, card.State));
        Assert.DoesNotContain(EventTypes.CustomerDeleted, _events.Types);
    }

    [UnitFact]
    public async Task GivenAnErasedCustomer_WhenErasedAgain_ThenItIsRefused()
    {
        // AF-02
        await EraseAsync();

        var output = await EraseAsync();

        Assert.Equal(SellerCustomerMessages.AlreadyErased, output.Errors.Single());
        Assert.Single(_events.Types, EventTypes.CustomerDeleted);
    }

    [UnitFact]
    public async Task GivenAViewer_WhenTheyEraseACustomer_ThenTheirRoleForbidsIt()
    {
        // AF-01
        var viewer = Guid.NewGuid();
        await _members.CreateAsync(Member.Create(_seller, viewer, "Cy", "cy@example.com", MemberRole.Viewer, s_start),
            Ct);

        var output = await EraseAsync(identity: viewer);

        Assert.Equal(SellerAccessMessages.RoleForbids, output.Errors.Single());
        Assert.Null(_customer.DeletedAt);
    }

    [UnitFact]
    public async Task GivenAnotherSellersCustomer_WhenAnAdminErasesThem_ThenTheyAreNotFound()
    {
        // AF-04
        var stranger = Customer.Create(Seller.Create("Beta", "BR", s_start), "bo@example.com", "Bo", "BR", null,
            s_start);
        await _customers.CreateAsync(stranger, Ct);

        var output = await EraseAsync(stranger);

        Assert.Equal(SellerCustomerMessages.NotFound, output.Errors.Single());
        Assert.Null(stranger.DeletedAt);
    }
}
