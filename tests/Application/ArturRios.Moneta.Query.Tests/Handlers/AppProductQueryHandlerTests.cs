using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Query.Handlers;
using ArturRios.Moneta.Query.Input;
using ArturRios.Moneta.Shared.Apps;
using ArturRios.Moneta.Shared.Messages;
using ArturRios.Util.Test.Attributes;
using ArturRios.Util.Test.Mock;

namespace ArturRios.Moneta.Query.Tests.Handlers;

public class AppProductQueryHandlerTests
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 14, 12, 0, 0, TimeSpan.Zero);

    private readonly AsyncFakeRepository<Integration, long> _integrations = new();
    private readonly AsyncFakeRepository<Product, long> _products = new();
    private readonly AsyncFakeRepository<Price, long> _prices = new();
    private readonly Guid _person = Guid.NewGuid();
    private readonly Seller _seller = Seller.Create("Alpha", "BR", s_now);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private ListAppProductsQueryHandler Handler() => new(new AppAccess(_integrations), _products, _prices);

    private async Task<Integration> IntegrationAsync()
    {
        var integration = Integration.Create(_seller, "App", _person, s_now);
        await _integrations.CreateAsync(integration, Token);

        return integration;
    }

    private async Task<Product> ProductAsync(string name, Seller? seller = null, ProductKind kind = ProductKind.Plan)
    {
        var product = Product.Create(seller ?? _seller, name, $"{name} plan", kind, _person, s_now);
        await _products.CreateAsync(product, Token);

        return product;
    }

    private async Task<Price> PriceAsync(Product product, long? brl, long? usd, bool perSeat = false)
    {
        var price = Price.Create(product, new PriceTerms(brl, usd,
            product.Kind == ProductKind.Plan ? PriceInterval.Monthly : null,
            product.Kind == ProductKind.Plan ? 7 : null, perSeat), _person, s_now);
        await _prices.CreateAsync(price, Token);

        return price;
    }

    [UnitFact]
    public async Task GivenACatalogue_WhenAnAppReadsIt_ThenItGetsTheLiveProductsWithTheirLivePricesAndAmounts()
    {
        // Given
        var integration = await IntegrationAsync();
        var pro = await ProductAsync("Pro");
        var both = await PriceAsync(pro, 1000, 200, perSeat: true);
        (await PriceAsync(pro, 900, null)).Archive(_person, s_now);
        var book = await ProductAsync("Book", kind: ProductKind.OneOff);
        await PriceAsync(book, null, 300);
        (await ProductAsync("Old")).Archive(_person, s_now);
        await PriceAsync(await ProductAsync("Theirs", Seller.Create("Beta", "BR", s_now)), 100, null);

        // When
        var output = await Handler().HandleAsync(new ListAppProductsQuery { IntegrationId = integration.PublicId },
            Token);

        // Then
        Assert.Equal([CheckoutMessages.ProductsRetrieved], output.Messages);
        var products = output.Data!.Products;
        Assert.Equal(["Pro", "Book"], products.Select(x => x.Name));
        var price = Assert.Single(products[0].Prices);
        Assert.Equal((both.PublicId, pro.PublicId, PriceInterval.Monthly, 7, true),
            (price.Id, price.ProductId, price.Interval!.Value, price.TrialDays!.Value, price.PerSeat));
        Assert.Equal([new AppAmount("BRL", 1000), new AppAmount("USD", 200)], price.Amounts);
        Assert.Equal((ProductKind.OneOff, "Book plan"), (products[1].Kind, products[1].Description));
        Assert.Equal([new AppAmount("USD", 300)], Assert.Single(products[1].Prices).Amounts);
    }

    [UnitFact]
    public async Task GivenASuspendedSeller_WhenItsAppReadsTheCatalogue_ThenItIsRefused()
    {
        // Given
        var integration = await IntegrationAsync();
        _seller.State = SellerState.Suspended;

        // When
        var output = await Handler().HandleAsync(new ListAppProductsQuery { IntegrationId = integration.PublicId },
            Token);

        // Then
        Assert.Equal([AppMessages.SellerSuspended], output.Errors);
    }

    [UnitFact]
    public async Task GivenADeletedIntegration_WhenItsAppReadsTheCatalogue_ThenTheKeyIsRefused()
    {
        // Given
        var integration = await IntegrationAsync();
        integration.Delete(_person, s_now);

        // When
        var output = await Handler().HandleAsync(new ListAppProductsQuery { IntegrationId = integration.PublicId },
            Token);

        // Then
        Assert.Equal([AppMessages.KeyRefused], output.Errors);
    }
}
