using ArturRios.Moneta.Command.Handlers;
using ArturRios.Moneta.Command.Input;
using ArturRios.Moneta.Command.Validation;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Shared.Apps;
using ArturRios.Moneta.Shared.Links;
using ArturRios.Moneta.Shared.Messages;
using ArturRios.Util.Test.Attributes;
using ArturRios.Util.Test.Mock;
using Microsoft.Extensions.Time.Testing;

namespace ArturRios.Moneta.Command.Tests.Handlers;

public class OpenCheckoutCommandHandlerTests
{
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 12, 14, 12, 0, 0, TimeSpan.Zero));
    private readonly AsyncFakeRepository<Integration, long> _integrations = new();
    private readonly AsyncFakeRepository<Price, long> _prices = new();
    private readonly AsyncFakeRepository<Coupon, long> _coupons = new();
    private readonly AsyncFakeRepository<Customer, long> _customers = new();
    private readonly AsyncFakeRepository<Checkout, long> _checkouts = new();
    private readonly Guid _person = Guid.NewGuid();
    private readonly Seller _seller;
    private readonly Integration _integration;

    public OpenCheckoutCommandHandlerTests()
    {
        _seller = Seller.Create("Alpha", "BR", _clock.GetUtcNow().AddDays(-30));
        _integration = Integration.Create(_seller, "App", _person, _clock.GetUtcNow());
        _integrations.CreateAsync(_integration).GetAwaiter().GetResult();
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private OpenCheckoutCommandHandler Handler() => new(new AppAccess(_integrations), _checkouts, _prices, _coupons,
        _customers, new OpenCheckoutCommandValidator(_clock), new Links(), _clock);

    private async Task<Price> PriceAsync(Seller? seller = null, bool perSeat = false, long? usd = 200,
        ProductKind kind = ProductKind.Plan)
    {
        var product = Product.Create(seller ?? _seller, "Pro", null, kind, _person, _clock.GetUtcNow());
        var price = Price.Create(product, new PriceTerms(1000, usd, kind == ProductKind.Plan ? PriceInterval.Monthly : null,
            null, perSeat), _person, _clock.GetUtcNow());
        await _prices.CreateAsync(price, Token);

        return price;
    }

    private async Task<Coupon> CouponAsync(string code = "WELCOME", decimal? percent = 10, long? amount = null,
        string? currency = null, DateTimeOffset? expires = null, int? maxUses = null, Product? only = null)
    {
        var coupon = Coupon.Create(_seller,
            new CouponTerms(code, percent, amount, currency, CouponDuration.Once, null, expires, maxUses),
            only is null ? [] : [only], _person, _clock.GetUtcNow());
        await _coupons.CreateAsync(coupon, Token);

        return coupon;
    }

    private OpenCheckoutCommand Open(Guid priceId) => new()
    {
        IntegrationId = _integration.PublicId,
        PriceId = priceId,
        Email = "ada@example.com",
        Reference = "user-42",
        Metadata = new Dictionary<string, string> { ["plan"] = "pro" },
        SuccessUrl = "https://app.example.com/ok",
        CancelUrl = "https://app.example.com/back"
    };

    [UnitFact]
    public async Task GivenAPrice_WhenAnAppOpensACheckout_ThenItIsOpenWithItsPageAndExpiresIn24Hours()
    {
        // Given
        var price = await PriceAsync();

        // When
        var output = await Handler().HandleAsync(Open(price.PublicId), Token);

        // Then
        Assert.True(output.Success, string.Join(", ", output.Errors));
        Assert.Equal([CheckoutMessages.Opened], output.Messages);
        var view = output.Data!.Checkout!;
        var saved = Assert.Single(_checkouts.Query());
        Assert.Equal(saved.PublicId, view.Id);
        Assert.Equal(new Uri($"https://ui.example.com/checkout/{saved.PublicId}"), view.Url);
        Assert.Equal((CheckoutState.Open, price.PublicId, 1, "ada@example.com", "user-42"),
            (view.State, view.PriceId, view.Quantity, view.Email, view.Reference));
        Assert.Equal(_clock.GetUtcNow().AddHours(24), view.ExpiresAt);
        Assert.Equal(new Dictionary<string, string> { ["plan"] = "pro" }, view.Metadata);
        Assert.Same(_integration, saved.Integration);
        Assert.Equal(_clock.GetUtcNow(), price.UsedAt);
    }

    [UnitFact]
    public async Task GivenTheSellersCustomer_WhenACheckoutIsOpenedForThem_ThenItIsTheirs()
    {
        // Given
        var price = await PriceAsync();
        var customer = Customer.Create(_seller, "ada@example.com", "Ada", "BR", null, _clock.GetUtcNow());
        await _customers.CreateAsync(customer, Token);
        var command = Open(price.PublicId);
        command.Email = null;
        command.CustomerId = customer.PublicId;

        // When
        var output = await Handler().HandleAsync(command, Token);

        // Then
        Assert.Equal(customer.PublicId, output.Data!.Checkout!.CustomerId);
    }

    [UnitFact]
    public async Task GivenAnotherSellersCustomer_WhenACheckoutIsOpenedForThem_ThenItIsAsIfTheyDidNotExist()
    {
        // Given
        var price = await PriceAsync();
        var other = Customer.Create(Seller.Create("Beta", "BR", _clock.GetUtcNow()), "ada@example.com", "Ada", "BR",
            null, _clock.GetUtcNow());
        await _customers.CreateAsync(other, Token);
        var command = Open(price.PublicId);
        command.Email = null;
        command.CustomerId = other.PublicId;

        // When
        var output = await Handler().HandleAsync(command, Token);

        // Then
        Assert.Equal([CheckoutMessages.CustomerNotFound], output.Errors);
        Assert.Empty(_checkouts.Query());
    }

    [UnitFact]
    public async Task GivenADeletedIntegration_WhenItsAppOpensACheckout_ThenTheKeyIsRefused()
    {
        // Given
        var price = await PriceAsync();
        _integration.Delete(_person, _clock.GetUtcNow());

        // When
        var output = await Handler().HandleAsync(Open(price.PublicId), Token);

        // Then
        Assert.Equal([AppMessages.KeyRefused], output.Errors);
    }

    [UnitFact]
    public async Task GivenASuspendedSeller_WhenItsAppOpensACheckout_ThenItIsRefused()
    {
        // Given
        var price = await PriceAsync();
        _seller.State = SellerState.Suspended;

        // When
        var output = await Handler().HandleAsync(Open(price.PublicId), Token);

        // Then
        Assert.Equal([AppMessages.SellerSuspended], output.Errors);
        Assert.Empty(_checkouts.Query());
    }

    [UnitFact]
    public async Task GivenAnotherSellersPrice_WhenACheckoutIsOpenedForIt_ThenItIsAsIfItDidNotExist()
    {
        // Given
        var other = await PriceAsync(Seller.Create("Beta", "BR", _clock.GetUtcNow()));

        // When
        var foreign = await Handler().HandleAsync(Open(other.PublicId), Token);
        var unknown = await Handler().HandleAsync(Open(Guid.NewGuid()), Token);

        // Then
        Assert.Equal([CheckoutMessages.PriceNotFound], foreign.Errors);
        Assert.Equal([CheckoutMessages.PriceNotFound], unknown.Errors);
        Assert.Null(other.UsedAt);
    }

    [UnitTheory]
    [InlineData(true, CheckoutMessages.ProductArchived)]
    [InlineData(false, CheckoutMessages.PriceArchived)]
    public async Task GivenAnArchivedProductOrPrice_WhenACheckoutIsOpenedForIt_ThenItIsRefused(bool product,
        string error)
    {
        // Given
        var price = await PriceAsync();

        if (product)
        {
            price.Product.Archive(_person, _clock.GetUtcNow());
        }
        else
        {
            price.Archive(_person, _clock.GetUtcNow());
        }

        // When
        var output = await Handler().HandleAsync(Open(price.PublicId), Token);

        // Then
        Assert.Equal([error], output.Errors);
        Assert.Empty(_checkouts.Query());
    }

    [UnitTheory]
    [InlineData(false, 3, false)]
    [InlineData(true, 3, true)]
    [InlineData(false, 1, true)]
    public async Task GivenAQuantity_WhenACheckoutIsOpened_ThenAboveOneNeedsAPerSeatPrice(bool perSeat, int quantity,
        bool opened)
    {
        // Given
        var price = await PriceAsync(perSeat: perSeat);
        var command = Open(price.PublicId);
        command.Quantity = quantity;

        // When
        var output = await Handler().HandleAsync(command, Token);

        // Then
        Assert.Equal(opened, output.Success);

        if (opened)
        {
            Assert.Equal(quantity, output.Data!.Checkout!.Quantity);
        }
        else
        {
            Assert.Equal([CheckoutMessages.QuantityNotPerSeat], output.Errors);
        }
    }

    [UnitFact]
    public async Task GivenAUsableCoupon_WhenACheckoutIsOpenedWithItsCodeInAnyCase_ThenItIsApplied()
    {
        // Given
        var price = await PriceAsync();
        await CouponAsync(only: price.Product);
        var command = Open(price.PublicId);
        command.CouponCode = " welcome ";

        // When
        var output = await Handler().HandleAsync(command, Token);

        // Then
        Assert.Equal("WELCOME", output.Data!.Checkout!.CouponCode);
    }

    public static TheoryData<string, string> CouponRefusals => new()
    {
        { "unknown", CheckoutMessages.CouponUnknown },
        { "archived", CheckoutMessages.CouponArchived },
        { "expired", CheckoutMessages.CouponExpired },
        { "used-up", CheckoutMessages.CouponUsedUp },
        { "other-product", CheckoutMessages.CouponNotForProduct },
        { "other-currency", CheckoutMessages.CouponCurrency }
    };

    [UnitTheory]
    [MemberData(nameof(CouponRefusals))]
    public async Task GivenAnUnusableCoupon_WhenACheckoutIsOpenedWithIt_ThenItIsRefusedNamingTheReason(string reason,
        string error)
    {
        // Given
        var price = await PriceAsync(usd: null);
        var now = _clock.GetUtcNow();

        switch (reason)
        {
            case "archived":
                (await CouponAsync()).Archive(_person, now);
                break;
            case "expired":
                await CouponAsync(expires: now);
                break;
            case "used-up":
                (await CouponAsync(maxUses: 1)).CountUse();
                break;
            case "other-product":
                await CouponAsync(only: Product.Create(_seller, "Other", null, ProductKind.Plan, _person, now));
                break;
            case "other-currency":
                await CouponAsync(percent: null, amount: 500, currency: "USD");
                break;
        }

        var command = Open(price.PublicId);
        command.CouponCode = "WELCOME";

        // When
        var output = await Handler().HandleAsync(command, Token);

        // Then
        Assert.Equal([error], output.Errors);
        Assert.Empty(_checkouts.Query());
    }

    [UnitFact]
    public async Task GivenAnInvalidRequest_WhenACheckoutIsOpened_ThenTheFieldErrorsAreReturned()
    {
        // Given
        var price = await PriceAsync();
        var command = Open(price.PublicId);
        command.SuccessUrl = "http://app.example.com/ok";
        command.Reference = new string('r', 201);

        // When
        var output = await Handler().HandleAsync(command, Token);

        // Then
        Assert.Equal([CheckoutMessages.ReferenceTooLong, CheckoutMessages.SuccessUrlInvalid], output.Errors);
        Assert.Null(price.UsedAt);
    }

    public static TheoryData<string, string> FieldRefusals => new()
    {
        { "no-price", CheckoutMessages.PriceRequired },
        { "quantity-0", CheckoutMessages.QuantityTooLow },
        { "both-customer-and-email", CheckoutMessages.CustomerOrEmail },
        { "bad-email", CheckoutMessages.EmailInvalid },
        { "expiry-past", CheckoutMessages.ExpiryPassed },
        { "expiry-25h", CheckoutMessages.ExpiryTooFar },
        { "cancel-relative", CheckoutMessages.CancelUrlInvalid },
        { "success-missing", CheckoutMessages.SuccessUrlInvalid },
        { "metadata-21", CheckoutMessages.MetadataTooMany },
        { "metadata-empty-key", CheckoutMessages.MetadataKeyInvalid },
        { "metadata-key-41", CheckoutMessages.MetadataKeyInvalid },
        { "metadata-value-501", CheckoutMessages.MetadataValueTooLong }
    };

    [UnitTheory]
    [MemberData(nameof(FieldRefusals))]
    public async Task GivenOneInvalidField_WhenACheckoutIsOpened_ThenItIsNamed(string field, string error)
    {
        // Given
        var price = await PriceAsync(perSeat: true);
        var command = Open(price.PublicId);
        var now = _clock.GetUtcNow();

        switch (field)
        {
            case "no-price":
                command.PriceId = null;
                break;
            case "quantity-0":
                command.Quantity = 0;
                break;
            case "both-customer-and-email":
                command.CustomerId = Guid.NewGuid();
                break;
            case "bad-email":
                command.Email = "ada";
                break;
            case "expiry-past":
                command.ExpiresAt = now;
                break;
            case "expiry-25h":
                command.ExpiresAt = now.AddHours(25);
                break;
            case "cancel-relative":
                command.CancelUrl = "/back";
                break;
            case "success-missing":
                command.SuccessUrl = null;
                break;
            case "metadata-21":
                command.Metadata = Enumerable.Range(0, 21).ToDictionary(i => $"k{i}", i => "v");
                break;
            case "metadata-empty-key":
                command.Metadata = new Dictionary<string, string> { [""] = "v" };
                break;
            case "metadata-key-41":
                command.Metadata = new Dictionary<string, string> { [new string('k', 41)] = "v" };
                break;
            case "metadata-value-501":
                command.Metadata = new Dictionary<string, string> { ["k"] = new string('v', 501) };
                break;
        }

        // When
        var output = await Handler().HandleAsync(command, Token);

        // Then
        Assert.Equal([error], output.Errors);
    }

    [UnitFact]
    public async Task GivenTheLimits_WhenACheckoutIsOpenedAtThem_ThenItIsOpened()
    {
        // Given
        var price = await PriceAsync();
        var command = Open(price.PublicId);
        command.ExpiresAt = _clock.GetUtcNow().AddHours(24);
        command.Reference = new string('r', 200);
        command.Metadata = Enumerable.Range(0, 20).ToDictionary(i => $"{i}".PadLeft(40, 'k'), _ => new string('v', 500));

        // When
        var output = await Handler().HandleAsync(command, Token);

        // Then
        Assert.True(output.Success, string.Join(", ", output.Errors));
        Assert.Equal(_clock.GetUtcNow().AddHours(24), output.Data!.Checkout!.ExpiresAt);
    }

    private sealed class Links : IUiLinks
    {
        public Uri Invitation(string token) => throw new NotSupportedException();

        public Uri Checkout(Guid checkoutId) => new($"https://ui.example.com/checkout/{checkoutId}");

        public Uri Bill(Guid billId) => throw new NotSupportedException();

        public Uri CustomerAreaLink(string token, Guid sellerId) => throw new NotSupportedException();
    }
}
