using ArturRios.Billing.Gateway;
using ArturRios.Billing.Testing;
using ArturRios.Moneta.Infrastructure.Payments;
using ArturRios.Util.Test.Attributes;

namespace ArturRios.Moneta.Infrastructure.Tests.Payments;

public class PaymentGatewayCatalogTests
{
    [UnitFact]
    public void GivenTheRegisteredFactories_WhenACompanyIsLookedUp_ThenItsFactoryIsFound()
    {
        // Arrange
        var fake = new FakePaymentGatewayFactory("fake");
        var other = new FakePaymentGatewayFactory("other");
        var catalog = new PaymentGatewayCatalog([fake, other]);

        // Act
        var found = catalog.Find("other");

        // Assert
        Assert.Same(other, found);
        Assert.Equal(["fake", "other"], catalog.Companies);
    }

    [UnitTheory]
    [InlineData("paddle")]
    [InlineData("")]
    [InlineData("FAKE")]
    public void GivenACompanyNoPackageIsRegisteredFor_WhenLookedUp_ThenNothingIsFound(string company)
    {
        // Arrange
        var catalog = new PaymentGatewayCatalog([new FakePaymentGatewayFactory("fake")]);

        // Act
        var found = catalog.Find(company);

        // Assert
        Assert.Null(found);
    }

    [UnitFact]
    public void GivenTwoFactoriesForOneCompany_WhenTheCatalogIsMade_ThenItRefusesToStart()
    {
        // Arrange
        IPaymentGatewayFactory[] factories = [new FakePaymentGatewayFactory("fake"), new FakePaymentGatewayFactory("fake")];

        // Act
        var making = () => new PaymentGatewayCatalog(factories);

        // Assert
        var exception = Assert.Throws<InvalidOperationException>(making);
        Assert.Contains("fake", exception.Message);
    }

    [UnitFact]
    public void GivenAnAccountsCredentials_WhenItsGatewayIsCreatedThroughTheCatalog_ThenTheFactoryCreatesIt()
    {
        // Arrange
        var catalog = new PaymentGatewayCatalog([new FakePaymentGatewayFactory("fake")]);
        var credentials = new Dictionary<string, string> { [FakePaymentGatewayFactory.AccountField] = "acct_1" };

        // Act
        var created = catalog.Find("fake")!.Create(credentials);

        // Assert
        Assert.Equal("fake", created.Value?.Company);
    }
}
