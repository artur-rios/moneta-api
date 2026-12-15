using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Util.Test.Attributes;

namespace ArturRios.Moneta.Domain.Tests.Entities;

/// <summary>UC-31 AF-11: a company updates a saved card, and Moneta stores its new details (FR-PM-11).</summary>
public class MethodUpdateTests
{
    private static readonly DateTimeOffset s_start = new(2027, 3, 1, 12, 0, 0, TimeSpan.Zero);

    private static PaymentMethod Card()
    {
        var seller = Seller.Create("Shop", "BR", s_start.AddYears(-1));
        var customer = Customer.Create(seller, "ada@example.com", "Ada", "BR", null, s_start);
        var account = PaymentAccount.Connect(seller, "stripe", "creds", 1, new Dictionary<string, string>(),
            [PaymentMethodKind.Card], ["BRL"], Guid.NewGuid(), s_start);

        return PaymentMethod.Card(customer, account, "pm_1", "cus_1", "visa", "4242", 12, 2027, "BR", s_start);
    }

    [UnitFact]
    public void GivenASavedCard_WhenItsCompanyUpdatesIt_ThenItHasTheNewBrandNumberExpiryAndCountry()
    {
        var card = Card();

        card.UpdateCard("mastercard", "5454", 3, 2031, "US");

        Assert.Equal(("mastercard", "5454", "2031-03", "US"),
            (card.CardBrand, card.CardLast4, card.CardExpiry, card.CardIssuerCountry));
        Assert.Equal(("pm_1", SavedMethodState.Usable), (card.Token, card.State));
    }
}
