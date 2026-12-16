using System.Text.Json;
using ArturRios.Billing.Testing;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Infrastructure.Payments;
using ArturRios.Moneta.Shared.Secrets;
using ArturRios.Util.Test.Attributes;
using Moq;

namespace ArturRios.Moneta.Infrastructure.Tests.Payments;

public class PaymentGatewaysTests
{
    private static readonly DateTimeOffset s_now = DateTimeOffset.UnixEpoch;

    private static PaymentAccount Account(string company, string stored) => PaymentAccount.Connect(
        Seller.Create("Alpha", "BR", s_now), company, stored, 1, new Dictionary<string, string>(),
        [PaymentMethodKind.Card], ["BRL"], Guid.NewGuid(), s_now);

    private static PaymentGateways Gateways(Func<string, string> unprotect)
    {
        var protector = new Mock<ISecretProtector>();
        protector.Setup(x => x.Unprotect(It.IsAny<string>())).Returns(unprotect);

        return new PaymentGateways(new PaymentGatewayCatalog([new FakePaymentGatewayFactory("fake")]), protector.Object);
    }

    [UnitFact]
    public void GivenAnAccountOfARegisteredCompany_WhenItsCardGatewayIsAsked_ThenItIsBuiltFromItsCredentials()
    {
        // Given
        var stored = JsonSerializer.Serialize(new Dictionary<string, string>
        {
            [FakePaymentGatewayFactory.AccountField] = "acct_1"
        });

        // When
        var gateway = Gateways(value => value).CardGateway(Account("fake", stored));

        // Then
        Assert.Equal("fake", Assert.IsType<FakePaymentGateway>(gateway).Company);
    }

    [UnitFact]
    public void GivenACompanyNoLongerRegistered_WhenItsCardGatewayIsAsked_ThenThereIsNone() =>
        Assert.Null(Gateways(value => value).CardGateway(Account("gone", "{}")));

    [UnitTheory]
    [InlineData("not json")]
    [InlineData("null")]
    public void GivenCredentialsThatCannotBeRead_WhenTheCardGatewayIsAsked_ThenThereIsNone(string unprotected) =>
        Assert.Null(Gateways(_ => unprotected).CardGateway(Account("fake", "stored")));

    [UnitFact]
    public void GivenCredentialsTheKeyCannotOpen_WhenTheCardGatewayIsAsked_ThenThereIsNone() =>
        Assert.Null(Gateways(_ => throw new System.Security.Cryptography.CryptographicException())
            .CardGateway(Account("fake", "stored")));

    [UnitFact]
    public void GivenAnAccountOfARegisteredCompany_WhenItsGatewayIsAsked_ThenTheSameAccountsGatewayIsGiven()
    {
        // Given
        var stored = JsonSerializer.Serialize(new Dictionary<string, string>
        {
            [FakePaymentGatewayFactory.AccountField] = "acct_2"
        });
        var gateways = Gateways(value => value);

        // When
        var gateway = gateways.Gateway(Account("fake", stored));

        // Then: the one its notifications are read through, and its card payments made through
        Assert.Same(gateways.CardGateway(Account("fake", stored)), gateway);
        Assert.Null(gateways.Gateway(Account("gone", stored)));
    }
}
