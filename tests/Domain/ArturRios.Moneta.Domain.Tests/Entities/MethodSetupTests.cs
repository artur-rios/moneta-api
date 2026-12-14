using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Util.Test.Attributes;

namespace ArturRios.Moneta.Domain.Tests.Entities;

/// <summary>UC-31: a customer adds a card for one of their subscriptions, and chooses its default and backup.</summary>
public class MethodSetupTests
{
    private static readonly DateTimeOffset s_start = new(2027, 3, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly Guid s_admin = Guid.NewGuid();
    private readonly Seller _seller = Seller.Create("Shop", "BR", s_start.AddYears(-1));
    private readonly Customer _customer;
    private readonly PaymentAccount _first;
    private readonly PaymentAccount _second;

    public MethodSetupTests()
    {
        _customer = Customer.Create(_seller, "ada@example.com", "Ada", "BR", null, s_start);
        _first = Account(7, ["BRL"]);
        _second = Account(8, ["BRL", "USD"]);
    }

    private PaymentAccount Account(long id, string[] currencies)
    {
        var account = PaymentAccount.Connect(_seller, "stripe", "creds", 1, new Dictionary<string, string>(),
            [PaymentMethodKind.Card], currencies, s_admin, s_start);
        account.Id = id;

        return account;
    }

    private Subscription SubscriptionIn(string currency)
    {
        var product = Product.Create(_seller, "Pro", null, ProductKind.Plan, s_admin, s_start);
        var price = Price.Create(product, new PriceTerms(currency == "BRL" ? 5_000 : null,
            currency == "USD" ? 1_000 : null, PriceInterval.Monthly, null, false), s_admin, s_start);
        var checkout = Checkout.Open(Integration.Create(_seller, "App", s_admin, s_start), new CheckoutTerms(price, 1,
            null, null, "ada@example.com", null, new Dictionary<string, string>(), "https://app.example.com/ok",
            "https://app.example.com/back", s_start.AddHours(2)), s_start);
        checkout.SetCustomerDetails("ada@example.com", "Ada", currency == "BRL" ? "BR" : "US", null);

        return Subscription.Start(checkout, _customer, null, false, s_start);
    }

    private PaymentMethod Card(PaymentAccount account, string? issuer) =>
        PaymentMethod.Card(_customer, account, "pm_1", "cus_1", "visa", "4242", 12, 2030, issuer, s_start);

    [UnitFact]
    public void GivenASubscription_WhenACardIsAddedForIt_ThenTheSetupIsInItsCurrencyAndNotYetSaved()
    {
        var subscription = SubscriptionIn("USD");

        var setup = MethodSetup.Start(subscription, s_start);

        Assert.Equal(("USD", _customer), (setup.Currency, setup.Customer));
        Assert.Same(subscription, setup.Subscription);
        Assert.Null(setup.PaymentMethod);
        Assert.False(setup.Saved);
        Assert.Null(setup.AttemptKey);
    }

    [UnitFact]
    public void GivenAnAttempt_WhenTheBankAsksAndTheCardIsThenSaved_ThenTheSetupKeepsTheCard()
    {
        var setup = MethodSetup.Start(SubscriptionIn("BRL"), s_start);
        var key = Guid.NewGuid();
        var card = Card(_first, "BR");

        setup.StartAttempt(_first, key);
        setup.AwaitConfirmation("seti_1");
        var waiting = (setup.AttemptKey, setup.ConfirmationId, setup.PaymentAccount);
        setup.Save(card);

        Assert.Equal((key, "seti_1", _first), waiting);
        Assert.True(setup.Saved);
        Assert.Same(card, setup.PaymentMethod);
        Assert.Null(setup.ConfirmationId);
    }

    [UnitFact]
    public void GivenAnAccountThatFailed_WhenTheAttemptIsReleased_ThenTheNextAttemptSkipsIt()
    {
        var setup = MethodSetup.Start(SubscriptionIn("BRL"), s_start);
        setup.StartAttempt(_first, Guid.NewGuid());
        setup.AwaitConfirmation("seti_1");

        setup.AccountFailed(_first);
        setup.AccountFailed(_first);
        setup.Release();

        Assert.True(setup.FailedAt(_first));
        Assert.False(setup.FailedAt(_second));
        Assert.Equal([7L], setup.FailedAccountIds);
        Assert.Equal((null, null, null), (setup.AttemptKey, setup.ConfirmationId, setup.PaymentAccount));
    }

    [UnitTheory]
    [InlineData("BR", "BRL", false)]
    [InlineData("BR", "USD", true)]
    [InlineData("US", "USD", false)]
    [InlineData(null, "USD", false)]
    public void GivenACard_WhenItIsCheckedForACurrency_ThenOnlyABrazilianCardOutsideBrlIsRefused(string? issuer,
        string currency, bool refused) =>
        Assert.Equal(refused, Card(_second, issuer).OnlyPaysBrl(currency));

    [UnitTheory]
    [InlineData(7, "USD", false)]
    [InlineData(8, "USD", true)]
    [InlineData(7, "BRL", true)]
    public void GivenACard_WhenItIsCheckedForACurrency_ThenItsAccountMustTakeIt(long accountId, string currency,
        bool takes) =>
        Assert.Equal(takes, Card(accountId == 7 ? _first : _second, "US").AccountTakes(currency));
}
