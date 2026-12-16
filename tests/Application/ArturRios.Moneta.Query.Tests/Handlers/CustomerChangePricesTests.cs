using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Query.Handlers;
using ArturRios.Moneta.Query.Input;
using ArturRios.Moneta.Shared.Messages;
using ArturRios.Util.Test.Attributes;
using ArturRios.Util.Test.Mock;

namespace ArturRios.Moneta.Query.Tests.Handlers;

/// <summary>UC-28 step 1: the prices a customer may move their subscription to, in its currency.</summary>
public class CustomerChangePricesTests
{
    private static readonly DateTimeOffset s_now = new(2027, 3, 10, 12, 0, 0, TimeSpan.Zero);

    private readonly AsyncFakeRepository<Subscription, long> _subscriptions = new();
    private readonly AsyncFakeRepository<Price, long> _prices = new();
    private readonly Guid _person = Guid.NewGuid();
    private readonly Seller _seller = Seller.Create("Alpha", "BR", s_now.AddYears(-1));
    private readonly Product _pro;
    private readonly Customer _ada;

    public CustomerChangePricesTests()
    {
        _pro = Product.Create(_seller, "Pro", null, ProductKind.Plan, _person, s_now);
        _ada = Customer.Create(_seller, "ada@example.com", "Ada", "BR", null, s_now);
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private Price PriceOf(Product product, long? brl, PriceInterval? interval = PriceInterval.Monthly,
        bool perSeat = false)
    {
        var price = Price.Create(product, new PriceTerms(brl, 900, interval, null, perSeat), _person, s_now);
        _prices.CreateAsync(price).GetAwaiter().GetResult();

        return price;
    }

    private async Task<Subscription> SubscribeAsync(Price price, Customer customer)
    {
        var checkout = Checkout.Open(Integration.Create(_seller, "App", _person, s_now), new CheckoutTerms(price, 1,
            null, null, customer.Email, null, new Dictionary<string, string>(), "https://app.example.com/ok",
            "https://app.example.com/back", s_now.AddHours(2)), s_now);
        checkout.SetCustomerDetails(customer.Email!, customer.Name!, "BR", null);
        var subscription = Subscription.Start(checkout, customer, null, trial: false, s_now);
        await _subscriptions.CreateAsync(subscription, Token);

        return subscription;
    }

    private Task<ArturRios.Output.DataOutput<ArturRios.Moneta.Query.Output.CustomerChangePricesQueryOutput?>> ListAsync(
        Subscription subscription, Customer customer) =>
        new ListCustomerChangePricesQueryHandler(_subscriptions, _prices).HandleAsync(
            new ListCustomerChangePricesQuery { SubscriptionId = subscription.PublicId, CustomerId = customer.PublicId },
            Token);

    [UnitFact]
    public async Task GivenTheSellersPlans_WhenTheCustomerAsks_ThenThePricesTheyCanMoveToAreListedInTheirCurrency()
    {
        // Given
        var current = PriceOf(_pro, 5_000);
        var yearly = PriceOf(_pro, 50_000, PriceInterval.Yearly, perSeat: true);
        PriceOf(_pro, 9_000).Archive(_person, s_now);
        PriceOf(_pro, null);
        PriceOf(Product.Create(_seller, "Setup", null, ProductKind.OneOff, _person, s_now), 2_000, null);
        var retired = Product.Create(_seller, "Old", null, ProductKind.Plan, _person, s_now);
        PriceOf(retired, 1_000);
        retired.Archive(_person, s_now);
        PriceOf(Product.Create(Seller.Create("Beta", "BR", s_now), "Max", null, ProductKind.Plan, _person, s_now),
            1_000);
        var subscription = await SubscribeAsync(current, _ada);

        // When
        var output = await ListAsync(subscription, _ada);

        // Then
        Assert.Equal(SubscriptionChangeMessages.PricesRetrieved, Assert.Single(output.Messages));
        var prices = output.Data!.Prices;
        Assert.Equal([current.PublicId, yearly.PublicId], prices.Select(x => x.Id));
        Assert.Equal(("Pro", PriceInterval.Monthly, 5_000L, "BRL", false, true),
            (prices[0].ProductName, prices[0].Interval, prices[0].Amount, prices[0].Currency, prices[0].PerSeat,
                prices[0].Current));
        Assert.Equal((50_000L, true, false), (prices[1].Amount, prices[1].PerSeat, prices[1].Current));
    }

    [UnitFact]
    public async Task GivenAnotherCustomersSubscription_WhenTheCustomerAsks_ThenItIsAsIfItDidNotExist()
    {
        var bob = Customer.Create(_seller, "bob@example.com", "Bob", "BR", null, s_now);
        var subscription = await SubscribeAsync(PriceOf(_pro, 5_000), bob);

        var output = await ListAsync(subscription, _ada);

        Assert.Equal(SubscriptionChangeMessages.SubscriptionNotFound, Assert.Single(output.Errors));
    }
}
