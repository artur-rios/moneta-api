using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Util.Test.Attributes;

namespace ArturRios.Moneta.Domain.Tests.Entities;

/// <summary>UC-32: a customer removes a saved method, or its company reports it unusable (FR-PA-12, FR-PM-07, FR-PM-09).</summary>
public class MethodRemovalTests
{
    private static readonly DateTimeOffset s_start = new(2027, 3, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly Guid s_admin = Guid.NewGuid();
    private readonly Seller _seller = Seller.Create("Shop", "BR", s_start.AddYears(-1));
    private readonly Customer _customer;
    private readonly PaymentAccount _account;
    private readonly PaymentMethod _first;
    private readonly PaymentMethod _second;
    private readonly Subscription _subscription;

    public MethodRemovalTests()
    {
        _customer = Customer.Create(_seller, "ada@example.com", "Ada", "BR", null, s_start);
        _account = PaymentAccount.Connect(_seller, "stripe", "creds", 1, new Dictionary<string, string>(),
            [PaymentMethodKind.Card], ["BRL"], s_admin, s_start);
        _account.Id = 7;
        _first = Card(1, "4242");
        _second = Card(2, "5454");
        _subscription = Subscription();
    }

    private PaymentMethod Card(long id, string last4)
    {
        var card = PaymentMethod.Card(_customer, _account, $"pm_{id}", "cus_1", "visa", last4, 12, 2030, "BR",
            s_start);
        card.Id = id;

        return card;
    }

    private Subscription Subscription()
    {
        var product = Product.Create(_seller, "Pro", null, ProductKind.Plan, s_admin, s_start);
        var price = Price.Create(product, new PriceTerms(5_000, null, PriceInterval.Monthly, null, false), s_admin,
            s_start);
        var checkout = Checkout.Open(Integration.Create(_seller, "App", s_admin, s_start), new CheckoutTerms(price, 1,
            null, null, "ada@example.com", null, new Dictionary<string, string>(), "https://app.example.com/ok",
            "https://app.example.com/back", s_start.AddHours(2)), s_start);
        checkout.SetCustomerDetails("ada@example.com", "Ada", "BR", null);

        return Domain.Entities.Subscription.Start(checkout, _customer, null, false, s_start);
    }

    [UnitFact]
    public void GivenASavedCard_WhenTheCustomerRemovesIt_ThenItIsNoLongerChargedAndItsRemovalAtTheCompanyIsDue()
    {
        _first.Remove(s_start.AddDays(1));

        Assert.Equal((SavedMethodState.Removed, s_start.AddDays(1), true),
            (_first.State, _first.RemovedAt, _first.RemovalDue));
        Assert.False(_first.Usable);
    }

    [UnitFact]
    public void GivenARemovedCard_WhenTheCompanyRemovedItToo_ThenNothingIsDue()
    {
        _first.Remove(s_start);

        _first.RemovedAtCompany();

        Assert.False(_first.RemovalDue);
        Assert.Equal(SavedMethodState.Removed, _first.State);
    }

    [UnitFact]
    public void GivenARemovedCard_WhenItsCompanyReportsItUnusable_ThenItStaysRemoved()
    {
        _first.Remove(s_start);

        _first.MarkUnusable();

        Assert.Equal(SavedMethodState.Removed, _first.State);
    }

    [UnitFact]
    public void GivenTheDefaultAndAUsableBackup_WhenTheDefaultIsDropped_ThenTheBackupIsTheDefault()
    {
        _subscription.UseMethods(_first, _second);

        Assert.True(_subscription.DropMethod(_first));

        Assert.Same(_second, _subscription.DefaultMethod);
        Assert.Equal((2L, (long?)null), (_subscription.DefaultMethodId, _subscription.BackupMethodId));
        Assert.Null(_subscription.BackupMethod);
    }

    [UnitFact]
    public void GivenTheDefaultAlone_WhenItIsDropped_ThenTheSubscriptionHasNoMethod()
    {
        _subscription.UseMethods(_first, null);

        Assert.True(_subscription.DropMethod(_first));

        Assert.Equal(((long?)null, (long?)null), (_subscription.DefaultMethodId, _subscription.BackupMethodId));
        Assert.Null(_subscription.DefaultMethod);
    }

    [UnitFact]
    public void GivenAnUnusableBackup_WhenTheDefaultIsDropped_ThenTheBackupIsNotMadeTheDefault()
    {
        _subscription.UseMethods(_first, _second);
        _second.MarkUnusable();

        Assert.True(_subscription.DropMethod(_first));

        Assert.Equal(((long?)null, (long?)null), (_subscription.DefaultMethodId, _subscription.BackupMethodId));
    }

    [UnitFact]
    public void GivenTheBackup_WhenItIsDropped_ThenTheDefaultStays()
    {
        _subscription.UseMethods(_first, _second);

        Assert.True(_subscription.DropMethod(_second));

        Assert.Same(_first, _subscription.DefaultMethod);
        Assert.Equal((1L, (long?)null), (_subscription.DefaultMethodId, _subscription.BackupMethodId));
    }

    [UnitFact]
    public void GivenAnotherMethod_WhenItIsDropped_ThenNothingChanges()
    {
        _subscription.UseMethods(_first, null);

        Assert.False(_subscription.DropMethod(_second));

        Assert.Equal(1L, _subscription.DefaultMethodId);
    }
}
