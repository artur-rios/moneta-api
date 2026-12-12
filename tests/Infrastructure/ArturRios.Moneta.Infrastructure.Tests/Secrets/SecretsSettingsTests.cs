using ArturRios.Moneta.Infrastructure.Configuration;
using ArturRios.Moneta.Infrastructure.Tests.Support;
using ArturRios.Util.Test.Attributes;

namespace ArturRios.Moneta.Infrastructure.Tests.Secrets;

public class SecretsSettingsTests
{
    [UnitFact]
    public void GivenACurrentKeyAlone_WhenRead_ThenItIsTheOnlyKey()
    {
        // Act
        var settings = TestSettings.Read(TestSettings.Valid());

        // Assert
        Assert.True(settings.IsValid, string.Join("; ", settings.Problems));
        Assert.Equal(2, settings.Secrets.Current.Version);
        Assert.Equal(Convert.FromBase64String(TestSettings.SecretsKey), settings.Secrets.Current.Key);
        Assert.Null(settings.Secrets.Previous);
    }

    [UnitFact]
    public void GivenAPreviousKey_WhenRead_ThenItIsKeptForDecryption()
    {
        // Arrange
        var values = TestSettings.Valid();
        values["MONETA_SECRETS_KEY_PREVIOUS"] = TestSettings.PreviousSecretsKey;
        values["MONETA_SECRETS_KEY_PREVIOUS_VERSION"] = "1";

        // Act
        var settings = TestSettings.Read(values);

        // Assert
        Assert.True(settings.IsValid, string.Join("; ", settings.Problems));
        Assert.Equal(1, settings.Secrets.Previous?.Version);
        Assert.Equal(Convert.FromBase64String(TestSettings.PreviousSecretsKey), settings.Secrets.Previous?.Key);
    }

    [UnitTheory]
    [InlineData("not base64 at all")]
    [InlineData("AAECAwQFBgcICQoLDA0ODw==")]
    public void GivenAKeyThatIsNot256BitsOfBase64_WhenRead_ThenItIsAProblemWithoutTheValue(string key)
    {
        // Act
        var settings = TestSettings.Read(TestSettings.ValidWith("MONETA_SECRETS_KEY", key));

        // Assert
        var problem = Assert.Single(settings.Problems);
        Assert.Equal("MONETA_SECRETS_KEY is not a 256-bit key in base64", problem);
        Assert.DoesNotContain(key, problem);
    }

    [UnitFact]
    public void GivenAPreviousKeyWithoutItsVersion_WhenRead_ThenTheVersionIsNamed()
    {
        // Act
        var settings = TestSettings.Read(TestSettings.ValidWith("MONETA_SECRETS_KEY_PREVIOUS",
            TestSettings.PreviousSecretsKey));

        // Assert
        Assert.Equal("MONETA_SECRETS_KEY_PREVIOUS_VERSION is not set", Assert.Single(settings.Problems));
    }

    [UnitFact]
    public void GivenAPreviousVersionWithoutItsKey_WhenRead_ThenTheKeyIsNamed()
    {
        // Act
        var settings = TestSettings.Read(TestSettings.ValidWith("MONETA_SECRETS_KEY_PREVIOUS_VERSION", "1"));

        // Assert
        Assert.Equal("MONETA_SECRETS_KEY_PREVIOUS is not set", Assert.Single(settings.Problems));
    }

    [UnitFact]
    public void GivenThePreviousKeyAtTheCurrentVersion_WhenRead_ThenItIsAProblem()
    {
        // Arrange
        var values = TestSettings.Valid();
        values["MONETA_SECRETS_KEY_PREVIOUS"] = TestSettings.PreviousSecretsKey;
        values["MONETA_SECRETS_KEY_PREVIOUS_VERSION"] = "2";

        // Act
        var settings = TestSettings.Read(values);

        // Assert
        Assert.Equal("MONETA_SECRETS_KEY_PREVIOUS_VERSION must differ from MONETA_SECRETS_KEY_VERSION",
            Assert.Single(settings.Problems));
    }
}
