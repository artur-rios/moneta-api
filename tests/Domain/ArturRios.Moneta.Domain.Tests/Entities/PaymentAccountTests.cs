using System.Text.Json;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Util.Test.Attributes;

namespace ArturRios.Moneta.Domain.Tests.Entities;

public class PaymentAccountTests
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 13, 12, 0, 0, TimeSpan.Zero);
    private static readonly Guid s_owner = Guid.NewGuid();

    private static PaymentAccount Connect(Seller seller, string company = "stripe", string[]? currencies = null) =>
        PaymentAccount.Connect(seller, company, "v1:protected", 1,
            new Dictionary<string, string> { ["api_key"] = "4242" }, [PaymentMethodKind.Card],
            currencies ?? ["USD", "BRL"], s_owner, s_now);

    [UnitFact]
    public void GivenAnOwner_WhenTheyConnectAnAccount_ThenItIsActiveWithWhatItServesAndRecordedWithoutSecrets()
    {
        // Given
        var seller = Seller.Create("Shop", "BR", s_now);

        // When
        var account = Connect(seller);

        // Then
        Assert.Equal("stripe", account.Company);
        Assert.Equal(PaymentAccountState.Active, account.State);
        Assert.Equal("v1:protected", account.Credentials);
        Assert.Equal(1, account.KeyVersion);
        Assert.Equal("4242", account.CredentialHints["api_key"]);
        Assert.Equal([PaymentMethodKind.Card], account.Methods);
        Assert.Equal(["BRL", "USD"], account.Currencies);
        Assert.Equal(s_now, account.ConnectedAt);
        Assert.Same(seller, account.Seller);

        var entry = Assert.Single(seller.Changes);
        Assert.Equal(ChangeRecordKind.PaymentAccount, entry.RecordKind);
        Assert.Equal(account.PublicId, entry.RecordId);
        Assert.Equal(s_owner, entry.Actor);
        Assert.Null(entry.Before);
        var after = JsonDocument.Parse(entry.After!).RootElement;
        Assert.Equal("stripe", after.GetProperty("company").GetString());
        Assert.Equal("Active", after.GetProperty("state").GetString());
        Assert.DoesNotContain("protected", entry.After);
        Assert.DoesNotContain("4242", entry.After);
    }

    [UnitFact]
    public void GivenCardAndPix_WhenAnAccountServesBothCurrencies_ThenPixIsServedInBrlOnly()
    {
        // Given
        var account = PaymentAccount.Connect(Seller.Create("Shop", "BR", s_now), "stripe", "v1:x", 1,
            new Dictionary<string, string>(), [PaymentMethodKind.Pix, PaymentMethodKind.Card], ["BRL", "USD"],
            s_owner, s_now);

        // When
        var served = account.Serves;

        // Then
        Assert.Equal(
        [
            (PaymentMethodKind.Card, "BRL"), (PaymentMethodKind.Card, "USD"), (PaymentMethodKind.Pix, "BRL")
        ], served);
    }

    [UnitTheory]
    [InlineData("sk_test_51abcdefgh", true, "efgh")]
    [InlineData("12345678", true, "")]
    [InlineData("pk_test_visible", false, "pk_test_visible")]
    [InlineData("BRL,USD", false, "BRL,USD")]
    public void GivenACredential_WhenItIsHinted_ThenASecretShowsAtMostItsLastFourCharacters(string value, bool secret,
        string expected)
    {
        // When
        var hint = PaymentAccount.Hint(value, secret);

        // Then
        Assert.Equal(expected, hint);
    }

    [UnitFact]
    public void GivenOrdersWithAnAccount_WhenAnotherIsConnected_ThenItGoesLastInEveryOrderItServes()
    {
        // Given
        var seller = Seller.Create("Shop", "BR", s_now);
        var first = Connect(seller, "first", ["BRL"]);
        var existing = PaymentOrders.Append(first, []);
        var second = Connect(seller, "second", ["BRL", "USD"]);

        // When
        var added = PaymentOrders.Append(second, existing);

        // Then
        Assert.Collection(existing,
            entry => Assert.Equal((PaymentMethodKind.Card, "BRL", 1), (entry.Method, entry.Currency, entry.Position)));
        Assert.Collection(added,
            entry =>
            {
                Assert.Same(second, entry.PaymentAccount);
                Assert.Equal((PaymentMethodKind.Card, "BRL", 2), (entry.Method, entry.Currency, entry.Position));
            },
            entry => Assert.Equal((PaymentMethodKind.Card, "USD", 1), (entry.Method, entry.Currency, entry.Position)));
    }

    [UnitFact]
    public void GivenAnAccount_WhenItsCredentialsAreEncryptedAgain_ThenOnlyTheStoredValueAndKeyVersionChange()
    {
        // Given
        var seller = Seller.Create("Shop", "BR", s_now);
        var account = Connect(seller);

        // When
        account.StoreCredentials("v2:again", 2);

        // Then
        Assert.Equal("v2:again", account.Credentials);
        Assert.Equal(2, account.KeyVersion);
        Assert.Equal("4242", account.CredentialHints["api_key"]);
        Assert.Single(seller.Changes);
    }
}
