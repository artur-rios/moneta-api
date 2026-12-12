using ArturRios.Moneta.Infrastructure.Configuration;
using ArturRios.Moneta.Infrastructure.Secrets;
using ArturRios.Moneta.Infrastructure.Tests.Support;
using ArturRios.Moneta.Shared.Secrets;
using ArturRios.Util.Test.Attributes;

namespace ArturRios.Moneta.Infrastructure.Tests.Secrets;

public class AesGcmSecretProtectorTests
{
    private static readonly SecretKey s_current = new(2, Convert.FromBase64String(TestSettings.SecretsKey));
    private static readonly SecretKey s_previous = new(1, Convert.FromBase64String(TestSettings.PreviousSecretsKey));

    private static AesGcmSecretProtector Protector(SecretKey current, SecretKey? previous = null) =>
        new(new SecretsSettings(current, previous));

    [UnitFact]
    public void GivenASecret_WhenProtectedAndUnprotected_ThenItComesBackUnderTheCurrentVersion()
    {
        // Arrange
        var protector = Protector(s_current);

        // Act
        var stored = protector.Protect("whsec_unit_test_value");

        // Assert
        Assert.StartsWith("v2:", stored);
        Assert.DoesNotContain("whsec_unit_test_value", stored);
        Assert.Equal("whsec_unit_test_value", protector.Unprotect(stored));
        Assert.Equal(2, protector.CurrentVersion);
        Assert.True(protector.IsCurrent(stored));
    }

    [UnitFact]
    public void GivenTheSameSecretTwice_WhenProtected_ThenEachUsesItsOwnNonce()
    {
        // Arrange
        var protector = Protector(s_current);

        // Act
        var first = protector.Protect("sk_test_same");
        var second = protector.Protect("sk_test_same");

        // Assert
        Assert.NotEqual(first, second);
    }

    [UnitFact]
    public void GivenAValueOfThePreviousVersion_WhenUnprotectedDuringARotation_ThenItIsReadAndNotCurrent()
    {
        // Arrange
        var stored = Protector(s_previous).Protect("sk_test_older");
        var protector = Protector(s_current, s_previous);

        // Act
        var read = protector.Unprotect(stored);

        // Assert
        Assert.Equal("sk_test_older", read);
        Assert.False(protector.IsCurrent(stored));
        Assert.True(protector.IsCurrent(protector.Protect(read)));
    }

    [UnitFact]
    public void GivenAValueOfAVersionNoLongerConfigured_WhenUnprotected_ThenItIsRefused()
    {
        // Arrange
        var stored = Protector(s_previous).Protect("sk_test_retired");
        var protector = Protector(s_current);

        // Act
        var reading = () => protector.Unprotect(stored);

        // Assert
        var exception = Assert.Throws<SecretUnreadableException>(reading);
        Assert.DoesNotContain("sk_test_retired", exception.Message);
    }

    [UnitTheory]
    [InlineData(0)]
    [InlineData(20)]
    [InlineData(40)]
    public void GivenATamperedValue_WhenUnprotected_ThenItIsRefused(int position)
    {
        // Arrange
        var protector = Protector(s_current);
        var stored = protector.Protect("whsec_tamper_target");
        var payload = Convert.FromBase64String(stored[3..]);
        payload[position] ^= 0x01;
        var tampered = "v2:" + Convert.ToBase64String(payload);

        // Act
        var reading = () => protector.Unprotect(tampered);

        // Assert
        Assert.Throws<SecretUnreadableException>(reading);
    }

    [UnitFact]
    public void GivenAValueRelabelledToAnotherVersion_WhenUnprotected_ThenItIsRefused()
    {
        // Arrange
        var key = new SecretKey(1, Convert.FromBase64String(TestSettings.SecretsKey));
        var protector = Protector(s_current, key);
        var stored = protector.Protect("whsec_relabel_target");

        // Act
        var reading = () => protector.Unprotect("v1:" + stored[3..]);

        // Assert
        Assert.Throws<SecretUnreadableException>(reading);
    }

    [UnitTheory]
    [InlineData("")]
    [InlineData("plain text")]
    [InlineData("v2")]
    [InlineData("vx:AAAA")]
    [InlineData("v2:not base64!")]
    [InlineData("v2:AAAA")]
    public void GivenSomethingThatIsNotAProtectedValue_WhenUnprotected_ThenItIsRefused(string stored)
    {
        // Arrange
        var protector = Protector(s_current);

        // Act
        var reading = () => protector.Unprotect(stored);

        // Assert
        Assert.Throws<SecretUnreadableException>(reading);
        Assert.False(protector.IsCurrent(stored));
    }

    [UnitFact]
    public void GivenAProtector_WhenAskedWhetherItWorks_ThenItReadsBackWhatItWrote()
    {
        // Act
        var works = Protector(s_current).SelfCheck();

        // Assert
        Assert.True(works);
    }
}
