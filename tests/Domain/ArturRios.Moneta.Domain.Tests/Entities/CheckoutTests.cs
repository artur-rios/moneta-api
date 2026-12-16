using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Util.Test.Attributes;

namespace ArturRios.Moneta.Domain.Tests.Entities;

public class CheckoutTests
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 14, 12, 0, 0, TimeSpan.Zero);
    private readonly Seller _seller = Seller.Create("Shop", "BR", s_now);

    private Price PerSeatPrice()
    {
        var product = Product.Create(_seller, "Pro", null, ProductKind.Plan, Guid.NewGuid(), s_now);

        return Price.Create(product, new PriceTerms(1000, 200, PriceInterval.Monthly, null, true), Guid.NewGuid(),
            s_now);
    }

    private CheckoutTerms Terms(Price price, Customer? customer = null, string? email = null) => new(price, 3, null,
        customer, email, "user-42", new Dictionary<string, string> { ["plan"] = "pro", ["team"] = "7" },
        "https://app.example.com/ok", "https://app.example.com/back", s_now.AddHours(2));

    [UnitFact]
    public void GivenTerms_WhenACheckoutIsOpened_ThenItIsOpenForTheIntegrationsSellerWithEveryTerm()
    {
        // Given
        var integration = Integration.Create(_seller, "App", Guid.NewGuid(), s_now);
        var price = PerSeatPrice();

        // When
        var checkout = Checkout.Open(integration, Terms(price, email: "ada@example.com"), s_now);

        // Then
        Assert.NotEqual(Guid.Empty, checkout.PublicId);
        Assert.Same(_seller, checkout.Seller);
        Assert.Same(integration, checkout.Integration);
        Assert.Same(price, checkout.Price);
        Assert.Equal((CheckoutState.Open, 3, "ada@example.com", "user-42"),
            (checkout.State, checkout.Quantity, checkout.Email, checkout.Reference));
        Assert.Equal(("https://app.example.com/ok", "https://app.example.com/back", s_now.AddHours(2), s_now),
            (checkout.SuccessUrl, checkout.CancelUrl, checkout.ExpiresAt, checkout.CreatedAt));
        Assert.Null(checkout.Customer);
        Assert.Null(checkout.Currency);
        Assert.Equal(new Dictionary<string, string> { ["plan"] = "pro", ["team"] = "7" }, checkout.MetadataEntries);
    }

    [UnitFact]
    public void GivenAPriceNeverUsed_WhenACheckoutIsOpened_ThenThePriceIsUsedFromNow()
    {
        // Given
        var price = PerSeatPrice();

        // When
        Checkout.Open(Integration.Create(_seller, "App", Guid.NewGuid(), s_now), Terms(price), s_now);

        // Then
        Assert.Equal(s_now, price.UsedAt);
        Assert.True(price.Frozen);
    }

    [UnitFact]
    public void GivenAPriceUsedBefore_WhenAnotherCheckoutIsOpened_ThenItKeepsItsFirstUse()
    {
        // Given
        var price = PerSeatPrice();
        var integration = Integration.Create(_seller, "App", Guid.NewGuid(), s_now);
        Checkout.Open(integration, Terms(price), s_now);

        // When
        Checkout.Open(integration, Terms(price), s_now.AddHours(1));

        // Then
        Assert.Equal(s_now, price.UsedAt);
    }

    [UnitFact]
    public void GivenACustomer_WhenACheckoutIsOpenedForThem_ThenItIsTheirs()
    {
        // Given
        var customer = Customer.Create(_seller, "Ada@Example.com", "Ada", "BR", null, s_now);

        // When
        var checkout = Checkout.Open(Integration.Create(_seller, "App", Guid.NewGuid(), s_now),
            Terms(PerSeatPrice(), customer), s_now);

        // Then
        Assert.Same(customer, checkout.Customer);
        Assert.Null(checkout.Email);
    }

    [UnitFact]
    public void GivenNoMetadata_WhenACheckoutIsOpened_ThenItsMetadataIsEmpty()
    {
        // When
        var checkout = Checkout.Open(Integration.Create(_seller, "App", Guid.NewGuid(), s_now),
            Terms(PerSeatPrice()) with { Metadata = new Dictionary<string, string>() }, s_now);

        // Then
        Assert.Empty(checkout.MetadataEntries);
        Assert.Equal("{}", checkout.Metadata);
    }

    [UnitFact]
    public void GivenACheckoutWithTheCustomersDetails_WhenTheirPersonalDataIsErased_ThenItsCopiesAreErasedToo()
    {
        // UC-41 step 3 (FR-CU-06)
        var checkout = Checkout.Open(Integration.Create(_seller, "App", Guid.NewGuid(), s_now),
            Terms(PerSeatPrice(), email: "ada@example.com"), s_now);
        checkout.SetCustomerDetails("ada@example.com", "Ada", "BR", "529.982.247-25");

        checkout.EraseCustomer();

        Assert.Equal(((string?)null, (string?)null, (string?)null, (string?)null),
            (checkout.Email, checkout.CustomerName, checkout.TaxNumber, checkout.Reference));
        Assert.Equal("BR", checkout.BillingCountry);
    }
}
