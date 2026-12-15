using ArturRios.Moneta.Domain.Entities;
using ArturRios.Util.Test.Attributes;

namespace ArturRios.Moneta.Domain.Tests.Entities;

public class CustomerTests
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 14, 12, 0, 0, TimeSpan.Zero);

    [UnitFact]
    public void GivenDetails_WhenACustomerIsCreated_ThenTheEmailIsKeptAndNormalizedIgnoringCase()
    {
        // Given
        var seller = Seller.Create("Shop", "BR", s_now);

        // When
        var customer = Customer.Create(seller, " Ada@Example.COM ", "Ada", "br", "user-42", s_now);

        // Then
        Assert.NotEqual(Guid.Empty, customer.PublicId);
        Assert.Same(seller, customer.Seller);
        Assert.Equal(("Ada@Example.COM", "ada@example.com", "Ada", "BR", "user-42", s_now),
            (customer.Email, customer.NormalizedEmail, customer.Name, customer.BillingCountry, customer.Reference,
                customer.CreatedAt));
        Assert.Empty(customer.TrialProducts);
        Assert.Null(customer.DeletedAt);
    }

    [UnitFact]
    public void GivenTwoSpellings_WhenNormalized_ThenTheyMatch() =>
        Assert.Equal(Customer.Normalize("ADA@example.com"), Customer.Normalize(" ada@EXAMPLE.com"));

    [UnitFact]
    public void GivenACustomer_WhenTheyChangeTheirDetails_ThenTheyAreKeptTrimmedAndTheTaxNumberWithoutPunctuation()
    {
        // UC-39 step 3 (FR-CA-06)
        var customer = Customer.Create(Seller.Create("Shop", "BR", s_now), "ada@example.com", "Ada", "US", null, s_now);

        customer.ChangeDetails(" Ada Lovelace ", "br", "529.982.247-25");

        Assert.Equal(("Ada Lovelace", "BR", "52998224725"), (customer.Name, customer.BillingCountry, customer.TaxNumber));

        customer.ChangeDetails("Ada", "US", "  ");

        Assert.Equal(("Ada", "US", (string?)null), (customer.Name, customer.BillingCountry, customer.TaxNumber));
    }

    [UnitFact]
    public void GivenACustomer_WhenTheirPersonalDataIsErased_ThenOnlyTheirCountryAndDatesRemain()
    {
        // UC-41 step 3 (FR-CU-06)
        var customer = Customer.Create(Seller.Create("Shop", "BR", s_now), "ada@example.com", "Ada", "BR", "user-42",
            s_now, "52998224725");

        customer.Erase(s_now.AddDays(1));

        Assert.Equal(((string?)null, (string?)null, (string?)null, (string?)null, (string?)null),
            (customer.Email, customer.NormalizedEmail, customer.Name, customer.TaxNumber, customer.Reference));
        Assert.Equal(("BR", s_now, (DateTimeOffset?)s_now.AddDays(1)),
            (customer.BillingCountry, customer.CreatedAt, customer.DeletedAt));
    }

    [UnitFact]
    public void GivenAnErasedCustomer_WhenErasedAgain_ThenItIsRefused()
    {
        // UC-41 AF-02
        var customer = Customer.Create(Seller.Create("Shop", "BR", s_now), "ada@example.com", "Ada", "BR", null, s_now);
        customer.Erase(s_now);

        Assert.Throws<InvalidOperationException>(() => customer.Erase(s_now.AddDays(1)));
        Assert.Equal(s_now, customer.DeletedAt);
    }
}
