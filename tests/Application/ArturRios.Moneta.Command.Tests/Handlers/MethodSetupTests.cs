using ArturRios.Billing.Gateway;
using ArturRios.Billing.Testing;
using ArturRios.Moneta.Command.Handlers;
using ArturRios.Moneta.Command.Input;
using ArturRios.Moneta.Command.Output;
using ArturRios.Moneta.Command.Tests.Support;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Shared.Messages;
using ArturRios.Output;
using ArturRios.Util.Test.Attributes;
using ArturRios.Util.Test.Mock;
using Microsoft.Extensions.Time.Testing;

namespace ArturRios.Moneta.Command.Tests.Handlers;

/// <summary>UC-31: a customer adds a card for a subscription, and chooses its default and backup methods.</summary>
public class MethodSetupTests
{
    private const string Token = "tok_visa";
    private static readonly DateTimeOffset s_start = new(2027, 3, 1, 12, 0, 0, TimeSpan.Zero);

    private readonly FakeTimeProvider _clock = new(s_start.AddDays(10));
    private readonly AsyncFakeRepository<MethodSetup, long> _setups = new();
    private readonly AsyncFakeRepository<PaymentMethod, long> _methods = new();
    private readonly AsyncFakeRepository<Subscription, long> _subscriptions = new();
    private readonly AsyncFakeRepository<PaymentOrderEntry, long> _orders = new();
    private readonly AccountGateways _gateways = new();
    private readonly Guid _person = Guid.NewGuid();
    private readonly Seller _seller;
    private readonly PaymentAccount _first;
    private readonly PaymentAccount _second;
    private readonly Customer _customer;

    public MethodSetupTests()
    {
        _seller = Seller.Create("Alpha", "BR", s_start.AddYears(-1));
        _first = Account(1, "first", ["BRL", "USD"]);
        _second = Account(2, "second", ["BRL", "USD"]);
        _customer = Customer.Create(_seller, "ada@example.com", "Ada", "BR", null, s_start);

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

    private PaymentAccount Account(long id, string company, string[] currencies)
    {
        var account = PaymentAccount.Connect(_seller, company, "creds", 1, new Dictionary<string, string>(),
            [PaymentMethodKind.Card], currencies, _person, s_start);
        account.Id = id;

        return account;
    }

    private MethodSetups Setups() =>
        new(_setups, _methods, _subscriptions, _orders, _gateways, new TestTransactions(), _clock);

    private async Task<Subscription> SubscriptionAsync(string currency = "BRL", Customer? customer = null)
    {
        var owner = customer ?? _customer;
        var product = Product.Create(_seller, "Pro", null, ProductKind.Plan, _person, s_start);
        var price = Price.Create(product, new PriceTerms(5_000, 1_000, PriceInterval.Monthly, null, false), _person,
            s_start);
        var checkout = Checkout.Open(Integration.Create(_seller, "App", _person, s_start), new CheckoutTerms(price, 1,
            null, null, owner.Email!, null, new Dictionary<string, string>(), "https://app.example.com/ok",
            "https://app.example.com/back", s_start.AddHours(2)), s_start);
        checkout.SetCustomerDetails(owner.Email!, "Ada", currency == "BRL" ? "BR" : "US", null);
        var subscription = Subscription.Start(checkout, owner, null, false, s_start);
        await _subscriptions.CreateAsync(subscription, Ct);

        return subscription;
    }

    private PaymentMethod Card(PaymentAccount account, string? issuer = "US", Customer? customer = null)
    {
        var method = PaymentMethod.Card(customer ?? _customer, account, $"pm_{Guid.NewGuid():N}", "cus_1", "visa",
            "4242", 12, 2030, issuer, s_start);
        _methods.CreateAsync(method).GetAwaiter().GetResult();

        return method;
    }

    private Task<DataOutput<MethodSetupCommandOutput?>> StartAsync(Subscription subscription,
        Customer? customer = null) =>
        new StartMethodSetupCommandHandler(Setups()).HandleAsync(new StartMethodSetupCommand
        {
            CustomerId = (customer ?? _customer).PublicId,
            SubscriptionId = subscription.PublicId
        }, Ct);

    private Task<DataOutput<MethodSetupCommandOutput?>> EntryAsync(Guid setupId, Customer? customer = null) =>
        new PrepareSetupCardEntryCommandHandler(Setups()).HandleAsync(new PrepareSetupCardEntryCommand
        {
            CustomerId = (customer ?? _customer).PublicId,
            SetupId = setupId
        }, Ct);

    private Task<DataOutput<MethodSetupCommandOutput?>> SaveAsync(Guid setupId, string? token = Token,
        Customer? customer = null) =>
        new SaveCardCommandHandler(Setups()).HandleAsync(new SaveCardCommand
        {
            CustomerId = (customer ?? _customer).PublicId,
            SetupId = setupId,
            EntryToken = token
        }, Ct);

    private Task<DataOutput<MethodSetupCommandOutput?>> RefreshAsync(Guid setupId) =>
        new RefreshMethodSetupCommandHandler(Setups()).HandleAsync(new RefreshMethodSetupCommand
        {
            CustomerId = _customer.PublicId,
            SetupId = setupId
        }, Ct);

    private Task<DataOutput<SubscriptionMethodsCommandOutput?>> ChooseAsync(Subscription subscription,
        PaymentMethod? defaultMethod, PaymentMethod? backup = null) =>
        new ChooseSubscriptionMethodsCommandHandler(Setups()).HandleAsync(new ChooseSubscriptionMethodsCommand
        {
            CustomerId = _customer.PublicId,
            SubscriptionId = subscription.PublicId,
            DefaultMethodId = defaultMethod?.PublicId,
            BackupMethodId = backup?.PublicId
        }, Ct);

    private async Task<Guid> StartedAsync(string currency = "BRL") =>
        (await StartAsync(await SubscriptionAsync(currency))).Data!.Setup.Id;

    private MethodSetup Setup => _setups.Query().Single();

    [UnitFact]
    public async Task GivenASubscription_WhenTheCustomerAddsACard_ThenItIsSavedThroughTheFirstAccountAsItsTokens()
    {
        // Given
        var subscription = await SubscriptionAsync("USD");

        // When (steps 1, 2 and 5)
        var entry = await StartAsync(subscription);
        var saved = await SaveAsync(entry.Data!.Setup.Id);

        // Then (FR-PM-01, FR-PM-04, FR-PM-06)
        Assert.Equal([PaymentMethodMessages.CardEntryReady], entry.Messages);
        Assert.Equal(("first", "Save", 0L, "USD"), (entry.Data.CardEntry!.Company, entry.Data.CardEntry.Mode,
            entry.Data.CardEntry.Amount, entry.Data.CardEntry.Currency));
        Assert.Equal([PaymentMethodMessages.Saved], saved.Messages);
        var card = _methods.Query().Single();
        Assert.Equal((SavedMethodKind.Card, _first.Id, _customer), (card.Kind, card.PaymentAccount.Id, card.Customer));
        Assert.False(string.IsNullOrEmpty(card.Token));
        Assert.Equal(card.PublicId, saved.Data!.Setup.Method!.Id);
        Assert.Null(subscription.DefaultMethod);
        Assert.Empty(Second.Calls);
    }

    [UnitFact]
    public async Task GivenACardAlreadySavedAtTheAccount_WhenAnotherIsAdded_ThenItIsSavedUnderTheSameCompanyCustomer()
    {
        Card(_first);
        var setupId = await StartedAsync();

        await SaveAsync(setupId);

        Assert.All(_methods.Query(), x => Assert.Equal("cus_1", x.CompanyCustomerToken));
    }

    [UnitFact]
    public async Task GivenACanceledSubscription_WhenACardIsAddedForIt_ThenItIsRefused()
    {
        var subscription = await SubscriptionAsync();
        subscription.Cancel(_clock.GetUtcNow());

        var entry = await StartAsync(subscription);

        Assert.Equal([PaymentMethodMessages.SubscriptionCanceled], entry.Errors);
        Assert.Empty(_setups.Query());
    }

    [UnitFact]
    public async Task GivenAnotherCustomersSubscriptionOrSetup_WhenTheCustomerUsesIt_ThenItIsAsIfItDidNotExist()
    {
        var other = Customer.Create(_seller, "bob@example.com", "Bob", "BR", null, s_start);
        var theirs = await SubscriptionAsync(customer: other);
        var mine = await StartedAsync();

        var subscription = await StartAsync(theirs);
        var entry = await EntryAsync(mine, other);
        var save = await SaveAsync(mine, customer: other);

        Assert.Equal([PaymentMethodMessages.SubscriptionNotFound], subscription.Errors);
        Assert.Equal([PaymentMethodMessages.SetupNotFound], entry.Errors);
        Assert.Equal([PaymentMethodMessages.SetupNotFound], save.Errors);
        Assert.Empty(_methods.Query());
    }

    [UnitFact]
    public async Task GivenTheFirstAccountCannotShowItsFields_WhenACardIsAdded_ThenTheNextAccountIsUsed()
    {
        First.Script(GatewayOperations.PrepareCardEntry, GatewayResult<CardEntry>.Unavailable("down"));

        var setupId = await StartedAsync();
        await SaveAsync(setupId);

        Assert.Equal(_second.Id, _methods.Query().Single().PaymentAccount.Id);
        Assert.Equal([_first.Id], Setup.FailedAccountIds);
    }

    [UnitFact]
    public async Task GivenTheFirstAccountFailsBeforeSaving_WhenTheCardIsSaved_ThenTheFieldsComeFromTheNextAccount()
    {
        First.Script(GatewayOperations.ConfirmCard,
            GatewayResult<CardConfirmation>.Unavailable("down", outcomeUnknown: false));
        var setupId = await StartedAsync();

        var failed = await SaveAsync(setupId);
        var entry = await EntryAsync(setupId);

        Assert.Equal([PaymentMethodMessages.CardAccountFailed], failed.Errors);
        Assert.Equal("second", entry.Data!.CardEntry!.Company);
        Assert.Empty(_methods.Query());
    }

    [UnitFact]
    public async Task GivenAnOutcomeTheCompanyLeftUnknown_WhenTheCardIsSaved_ThenItIsTriedAgainAtTheSameAccount()
    {
        First.ScriptActedButUnknown(GatewayOperations.ConfirmCard);
        var setupId = await StartedAsync();

        var failed = await SaveAsync(setupId);
        var entry = await EntryAsync(setupId);

        Assert.Equal([PaymentMethodMessages.CardAccountFailed], failed.Errors);
        Assert.Equal("first", entry.Data!.CardEntry!.Company);
        Assert.Empty(Setup.FailedAccountIds);
    }

    [UnitFact]
    public async Task GivenEveryAccountFailing_WhenACardIsAdded_ThenCardEntryIsUnavailable()
    {
        _gateways.Broken.UnionWith([_first.Id, _second.Id]);

        var entry = await StartAsync(await SubscriptionAsync());

        Assert.Equal([PaymentMethodMessages.CardUnavailable], entry.Errors);
    }

    [UnitFact]
    public async Task GivenNoCardAccountInTheCurrency_WhenACardIsAdded_ThenCardIsNotOffered()
    {
        foreach (var entry in _orders.Query().Where(x => x.Currency == "USD").ToList())
        {
            await _orders.DeleteAsync(entry, Ct);
        }

        var refused = await StartAsync(await SubscriptionAsync("USD"));

        Assert.Equal([PaymentMethodMessages.CardNotOffered], refused.Errors);
    }

    [UnitFact]
    public async Task GivenADeclinedCard_WhenItIsSaved_ThenNothingIsSavedAndAnotherMayBeTried()
    {
        First.Script(GatewayOperations.ConfirmCard, GatewayResult<CardConfirmation>.Declined("card_declined"));
        var setupId = await StartedAsync();

        var declined = await SaveAsync(setupId);
        await EntryAsync(setupId);
        var saved = await SaveAsync(setupId);

        Assert.Equal([PaymentMethodMessages.Declined], declined.Errors);
        Assert.Equal([PaymentMethodMessages.Saved], saved.Messages);
        Assert.Equal(_first.Id, _methods.Query().Single().PaymentAccount.Id);
    }

    [UnitFact]
    public async Task GivenACardIssuedInBrazil_WhenSavedForAUsdSubscription_ThenTheCompanysRefusalIsADecline()
    {
        First.SetIssuerCountry(Token, "BR");
        var setupId = await StartedAsync("USD");

        var refused = await SaveAsync(setupId);

        Assert.Equal([PaymentMethodMessages.CardCurrencyMismatch], refused.Errors);
        Assert.Empty(_methods.Query());
        Assert.Empty(Setup.FailedAccountIds);
    }

    [UnitFact]
    public async Task GivenACompanyThatSavesABrazilianCardForUsd_WhenItAnswers_ThenMonetaStillRefusesIt()
    {
        First.Script(GatewayOperations.ConfirmCard, GatewayResult<CardConfirmation>.Succeeded(
            CardConfirmation.Complete("seti_1", CardEntryModes.Save, null!, new SavedMethod
            {
                Token = "pm_br",
                CustomerToken = "cus_9",
                Brand = "visa",
                Last4 = "4242",
                ExpiryMonth = 1,
                ExpiryYear = 2031,
                IssuerCountry = "BR"
            })));
        var setupId = await StartedAsync("USD");

        var refused = await SaveAsync(setupId);

        Assert.Equal([PaymentMethodMessages.CardCurrencyMismatch], refused.Errors);
        Assert.Empty(_methods.Query());
    }

    [UnitTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task GivenTheBanksStep_WhenTheCustomerReturns_ThenTheCardIsSavedOnlyOnceConfirmed(bool confirmed)
    {
        First.Script(GatewayOperations.ConfirmCard, GatewayResult<CardConfirmation>.NeedsCustomer("seti_secret"));
        var setupId = await StartedAsync();

        var waiting = await SaveAsync(setupId);
        var stillWaiting = await RefreshAsync(setupId);
        First.CompleteCustomerStep(Setup.ConfirmationId!, confirmed);
        var returned = await RefreshAsync(setupId);

        Assert.Equal([PaymentMethodMessages.NeedsCustomer], waiting.Messages);
        Assert.Equal("seti_secret", waiting.Data!.CustomerAction);
        Assert.Equal([PaymentMethodMessages.NeedsCustomer], stillWaiting.Messages);
        Assert.Equal(confirmed, returned.Success);
        Assert.Equal(confirmed ? 1 : 0, _methods.Query().Count());
    }

    [UnitFact]
    public async Task GivenTheBanksStep_WhenTheCompanyNotifiesTheCardSaved_ThenItIsStoredFromTheConfirmation()
    {
        First.Script(GatewayOperations.ConfirmCard, GatewayResult<CardConfirmation>.NeedsCustomer("seti_secret"));
        var setupId = await StartedAsync();
        await SaveAsync(setupId);
        var confirmationId = Setup.ConfirmationId!;
        First.CompleteCustomerStep(confirmationId, true);

        var applied = await Setups().ApplyAsync(_first, new GatewayEvent("evt_1", GatewayEventTypes.MethodSaved,
            confirmationId, _clock.GetUtcNow(), null), Ct);
        var again = await Setups().ApplyAsync(_first, new GatewayEvent("evt_2", GatewayEventTypes.MethodSaved,
            confirmationId, _clock.GetUtcNow(), null), Ct);
        var other = await Setups().ApplyAsync(_first, new GatewayEvent("evt_3", GatewayEventTypes.PaymentSucceeded,
            "pi_1", _clock.GetUtcNow(), null), Ct);

        Assert.Equal(EventApplication.Applied, applied);
        Assert.Null(again);
        Assert.Null(other);
        Assert.Single(_methods.Query());
        Assert.True(Setup.Saved);
    }

    [UnitFact]
    public async Task GivenACardAlreadySaved_WhenTheSetupIsUsedAgain_ThenItIsRefusedAndRefreshSaysSaved()
    {
        var setupId = await StartedAsync();
        await SaveAsync(setupId);

        var entry = await EntryAsync(setupId);
        var save = await SaveAsync(setupId);
        var refresh = await RefreshAsync(setupId);

        Assert.Equal([PaymentMethodMessages.AlreadySaved], entry.Errors);
        Assert.Equal([PaymentMethodMessages.AlreadySaved], save.Errors);
        Assert.Equal([PaymentMethodMessages.Saved], refresh.Messages);
        Assert.Single(_methods.Query());
    }

    [UnitFact]
    public async Task GivenNoCardFieldsOrNoToken_WhenTheCardIsSaved_ThenTheCustomerIsAskedForThemFirst()
    {
        var setupId = await StartedAsync();
        Setup.Release();

        var noEntry = await SaveAsync(setupId);
        await EntryAsync(setupId);
        var noToken = await SaveAsync(setupId, " ");

        Assert.Equal([PaymentMethodMessages.CardEntryMissing], noEntry.Errors);
        Assert.Equal([PaymentMethodMessages.EntryTokenRequired], noToken.Errors);
        Assert.Empty(_methods.Query());
    }

    [UnitFact]
    public async Task GivenTwoSavedCards_WhenTheCustomerChoosesDefaultAndBackup_ThenTheSubscriptionChargesThem()
    {
        var subscription = await SubscriptionAsync();
        var (main, spare) = (Card(_first), Card(_second));

        var chosen = await ChooseAsync(subscription, main, spare);
        var cleared = await ChooseAsync(subscription, spare);

        Assert.Equal([PaymentMethodMessages.MethodsChosen], chosen.Messages);
        Assert.Equal((main.PublicId, spare.PublicId), (chosen.Data!.DefaultMethod.Id, chosen.Data.BackupMethod!.Id));
        Assert.Equal((spare, null), (subscription.DefaultMethod, subscription.BackupMethod));
        Assert.Null(cleared.Data!.BackupMethod);
    }

    [UnitFact]
    public async Task GivenAChoiceThatBreaksARule_WhenTheCustomerChooses_ThenEachIsRefusedAndNothingChanges()
    {
        var subscription = await SubscriptionAsync("USD");
        var usdOnly = Account(3, "third", ["BRL"]);
        var (card, brazilian, otherCurrency, unusable) =
            (Card(_first), Card(_first, "BR"), Card(usdOnly), Card(_second));
        unusable.MarkUnusable();
        var theirs = Card(_first, customer: Customer.Create(_seller, "bob@example.com", "Bob", "BR", null, s_start));

        var outcomes = new[]
        {
            await ChooseAsync(subscription, null),
            await ChooseAsync(subscription, card, card),
            await ChooseAsync(subscription, theirs),
            await ChooseAsync(subscription, card, brazilian),
            await ChooseAsync(subscription, otherCurrency),
            await ChooseAsync(subscription, unusable)
        };

        Assert.Equal([
            PaymentMethodMessages.DefaultRequired, PaymentMethodMessages.BackupSameAsDefault,
            PaymentMethodMessages.MethodNotFound, PaymentMethodMessages.BrazilianCardForOtherCurrency,
            PaymentMethodMessages.MethodCurrencyNotTaken, PaymentMethodMessages.MethodUnusable
        ], outcomes.Select(x => x.Errors.Single()));
        Assert.Null(subscription.DefaultMethod);
    }

    [UnitFact]
    public async Task GivenACanceledOrAnotherCustomersSubscription_WhenMethodsAreChosen_ThenItIsRefused()
    {
        var canceled = await SubscriptionAsync();
        canceled.Cancel(_clock.GetUtcNow());
        var theirs = await SubscriptionAsync(customer: Customer.Create(_seller, "bob@example.com", "Bob", "BR", null,
            s_start));
        var card = Card(_first);

        Assert.Equal([PaymentMethodMessages.SubscriptionCanceled], (await ChooseAsync(canceled, card)).Errors);
        Assert.Equal([PaymentMethodMessages.SubscriptionNotFound], (await ChooseAsync(theirs, card)).Errors);
    }
}
