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
}
