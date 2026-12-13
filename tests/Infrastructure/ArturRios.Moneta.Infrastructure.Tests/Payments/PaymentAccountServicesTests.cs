using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Infrastructure.Configuration;
using ArturRios.Moneta.Infrastructure.Payments;
using ArturRios.Moneta.Shared.Payments;
using ArturRios.Util.Test.Attributes;

namespace ArturRios.Moneta.Infrastructure.Tests.Payments;

public class PaymentAccountServicesTests
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 13, 12, 0, 0, TimeSpan.Zero);

    [UnitTheory]
    [InlineData("stripe", "sk_live_abc", PaymentCredentialMode.Live)]
    [InlineData("stripe", "rk_live_abc", PaymentCredentialMode.Live)]
    [InlineData("stripe", "sk_test_abc", PaymentCredentialMode.Sandbox)]
    [InlineData("stripe", "rk_test_abc", PaymentCredentialMode.Sandbox)]
    [InlineData("stripe", "something_else", PaymentCredentialMode.Unknown)]
    [InlineData("fake", "sk_live_abc", PaymentCredentialMode.Unknown)]
    public void GivenACompanysCredentials_WhenTheirModeIsRead_ThenStripesKeysSayWhichAndOthersDoNot(string company,
        string apiKey, PaymentCredentialMode expected)
    {
        // Given
        var modes = new PaymentCredentialModes(production: false);

        // When
        var mode = modes.ModeOf(company, new Dictionary<string, string> { ["api_key"] = apiKey });

        // Then
        Assert.Equal(expected, mode);
    }

    [UnitFact]
    public void GivenStripeCredentialsWithoutAKey_WhenTheirModeIsRead_ThenItIsUnknown()
    {
        // When
        var mode = new PaymentCredentialModes(production: true).ModeOf("stripe", new Dictionary<string, string>());

        // Then
        Assert.Equal(PaymentCredentialMode.Unknown, mode);
    }

    [UnitTheory]
    [InlineData("https://moneta-api-dev.techcraftsmen.net")]
    [InlineData("https://moneta-api-dev.techcraftsmen.net/")]
    public void GivenTheApisPublicAddress_WhenAnAccountsNotificationAddressIsBuilt_ThenItIsUnderIt(string apiUrl)
    {
        // Given
        var addresses = new PaymentNotificationAddresses(
            new PublicAddressSettings(new Uri("https://moneta-dev.techcraftsmen.net/"), new Uri(apiUrl)));
        var account = PaymentAccount.Connect(Seller.Create("Shop", "BR", s_now), "stripe", "v1:x", 1,
            new Dictionary<string, string>(), [PaymentMethodKind.Card], ["BRL"], Guid.NewGuid(), s_now);

        // When
        var address = addresses.For(account);

        // Then
        Assert.Equal(new Uri($"https://moneta-api-dev.techcraftsmen.net/webhooks/stripe/{account.PublicId}"), address);
    }
}
