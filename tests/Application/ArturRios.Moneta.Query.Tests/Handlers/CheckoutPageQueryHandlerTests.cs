using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Query.Handlers;
using ArturRios.Moneta.Query.Input;
using ArturRios.Moneta.Shared.Checkouts;
using ArturRios.Moneta.Shared.Messages;
using ArturRios.Util.Test.Attributes;
using ArturRios.Util.Test.Mock;
using Microsoft.Extensions.Time.Testing;

namespace ArturRios.Moneta.Query.Tests.Handlers;

public class CheckoutPageQueryHandlerTests
{
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 12, 14, 12, 0, 0, TimeSpan.Zero));
    private readonly AsyncFakeRepository<Checkout, long> _checkouts = new();
    private readonly AsyncFakeRepository<PaymentOrderEntry, long> _orders = new();
    private readonly AsyncFakeRepository<ManualPix, long> _manualPixes = new();
    private readonly AsyncFakeRepository<Customer, long> _customers = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private GetCheckoutPageQueryHandler Handler() =>
        new(new CheckoutPages(_checkouts, _orders, _manualPixes, _customers, _clock));

    private async Task<Checkout> OpenAsync()
    {
        var now = _clock.GetUtcNow();
        var person = Guid.NewGuid();
        var seller = Seller.Create("Alpha", "BR", now);
        var product = Product.Create(seller, "Pro", null, ProductKind.Plan, person, now);
        var price = Price.Create(product, new PriceTerms(1000, null, PriceInterval.Monthly, 7, false), person, now);
        var checkout = Checkout.Open(Integration.Create(seller, "App", person, now), new CheckoutTerms(price, 1, null,
            null, "ada@example.com", null, new Dictionary<string, string>(), "https://a.example/ok",
            "https://a.example/back", now.AddHours(1)), now);
        await _checkouts.CreateAsync(checkout, Ct);

        return checkout;
    }

    [UnitTheory]
    [InlineData(0, CheckoutState.Open)]
    [InlineData(2, CheckoutState.Expired)]
    public async Task GivenACheckout_WhenItsPageIsRead_ThenItShowsThePriceAndItsStateAtThatHour(int hoursLater,
        CheckoutState state)
    {
        // Given
        var checkout = await OpenAsync();
        _clock.Advance(TimeSpan.FromHours(hoursLater));

        // When
        var output = await Handler().HandleAsync(new GetCheckoutPageQuery { CheckoutId = checkout.PublicId }, Ct);

        // Then
        Assert.Equal([CheckoutPageMessages.Retrieved], output.Messages);
        var view = output.Data!.Checkout;
        Assert.Equal((state, "Alpha", "Pro", 7, "ada@example.com"),
            (view.State, view.SellerName, view.ProductName, view.TrialDays!.Value, view.Email));
        Assert.Null(view.Total);
        Assert.Empty(view.Methods);
    }

    [UnitFact]
    public async Task GivenNoCheckout_WhenItsPageIsRead_ThenItDoesNotExist()
    {
        // When
        var output = await Handler().HandleAsync(new GetCheckoutPageQuery { CheckoutId = Guid.NewGuid() }, Ct);

        // Then
        Assert.Equal([CheckoutPageMessages.NotFound], output.Errors);
    }
}
