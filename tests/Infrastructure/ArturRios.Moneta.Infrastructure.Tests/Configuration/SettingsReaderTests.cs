using ArturRios.Moneta.Infrastructure.Configuration;
using ArturRios.Moneta.Infrastructure.Tests.Support;
using ArturRios.Util.Test.Attributes;

namespace ArturRios.Moneta.Infrastructure.Tests.Configuration;

public class SettingsReaderTests
{
    private static SettingsReader With(string name, string? value) =>
        TestSettings.Reader(new Dictionary<string, string?> { [name] = value });

    [UnitTheory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\"\"")]
    public void GivenAnUnsetValue_WhenRequired_ThenTheSettingIsNamedAsNotSet(string? value)
    {
        // Arrange
        var reader = With("MONETA_EXAMPLE", value);

        // Act
        var read = reader.Required("MONETA_EXAMPLE");

        // Assert
        Assert.Equal(string.Empty, read);
        Assert.Equal("MONETA_EXAMPLE is not set", Assert.Single(reader.Problems));
    }

    [UnitFact]
    public void GivenAValueWithSurroundingSpace_WhenRead_ThenItIsTrimmed()
    {
        // Arrange
        var reader = With("MONETA_EXAMPLE", "  value  ");

        // Act
        var read = reader.Required("MONETA_EXAMPLE");

        // Assert
        Assert.Equal("value", read);
        Assert.Empty(reader.Problems);
    }

    [UnitTheory]
    [InlineData("too-short-secret")]
    [InlineData("a secret with spaces that is long enough to pass")]
    [InlineData("a-secret-with-a-non-ascii-character-é-in-it-long")]
    public void GivenAnUnusableSecret_WhenRead_ThenTheProblemNamesTheSettingButNeverTheValue(string secret)
    {
        // Arrange
        var reader = With("MONETA_SECRET", secret);

        // Act
        var read = reader.RequiredSecret("MONETA_SECRET", 32);

        // Assert
        Assert.Equal(string.Empty, read);
        var problem = Assert.Single(reader.Problems);
        Assert.StartsWith("MONETA_SECRET ", problem);
        Assert.DoesNotContain(secret, problem);
    }

    [UnitFact]
    public void GivenAnUnsetOptionalSecret_WhenRead_ThenItIsNullWithoutAProblem()
    {
        // Arrange
        var reader = With("MONETA_SECRET", null);

        // Act
        var read = reader.OptionalSecret("MONETA_SECRET", 32);

        // Assert
        Assert.Null(read);
        Assert.Empty(reader.Problems);
    }

    [UnitTheory]
    [InlineData("not a url")]
    [InlineData("ftp://heimdall.test")]
    [InlineData("/relative/path")]
    public void GivenSomethingOtherThanAnHttpAddress_WhenReadAsOne_ThenItIsAProblem(string value)
    {
        // Arrange
        var reader = With("MONETA_URL", value);

        // Act
        reader.RequiredHttpUri("MONETA_URL");

        // Assert
        Assert.Equal("MONETA_URL is not an absolute http or https address", Assert.Single(reader.Problems));
    }

    [UnitFact]
    public void GivenAnUnsetAddress_WhenReadAsOne_ThenOnlyTheMissingSettingIsAProblem()
    {
        // Arrange
        var reader = With("MONETA_URL", null);

        // Act
        reader.RequiredHttpUri("MONETA_URL");

        // Assert
        Assert.Equal("MONETA_URL is not set", Assert.Single(reader.Problems));
    }

    [UnitTheory]
    [InlineData("not-a-uuid", "MONETA_ID is not a UUID")]
    [InlineData(null, "MONETA_ID is not set")]
    public void GivenSomethingOtherThanAUuid_WhenReadAsOne_ThenItIsAProblem(string? value, string expected)
    {
        // Arrange
        var reader = With("MONETA_ID", value);

        // Act
        var id = reader.RequiredGuid("MONETA_ID");

        // Assert
        Assert.Equal(Guid.Empty, id);
        Assert.Equal(expected, Assert.Single(reader.Problems));
    }

    [UnitTheory]
    [InlineData(null, 7L)]
    [InlineData("42", 42L)]
    public void GivenAnUnsetOrValidNumber_WhenRead_ThenItIsTheValueOrTheFallback(string? value, long expected)
    {
        // Arrange
        var reader = With("MONETA_NUMBER", value);

        // Act
        var number = reader.Number("MONETA_NUMBER", 7, 1, 100);

        // Assert
        Assert.Equal(expected, number);
        Assert.Empty(reader.Problems);
    }

    [UnitTheory]
    [InlineData("0")]
    [InlineData("101")]
    [InlineData("ten")]
    public void GivenANumberOutOfRangeOrNotANumber_WhenRead_ThenItIsAProblemAndTheFallbackIsUsed(string value)
    {
        // Arrange
        var reader = With("MONETA_NUMBER", value);

        // Act
        var number = reader.Number("MONETA_NUMBER", 7, 1, 100);

        // Assert
        Assert.Equal(7, number);
        Assert.Equal("MONETA_NUMBER is not a whole number from 1 to 100", Assert.Single(reader.Problems));
    }

    [UnitTheory]
    [InlineData(null, false, false)]
    [InlineData("true", false, true)]
    [InlineData("False", true, false)]
    public void GivenAnUnsetOrValidFlag_WhenRead_ThenItIsTheValueOrTheFallback(string? value, bool fallback, bool expected)
    {
        // Arrange
        var reader = With("MONETA_FLAG", value);

        // Act
        var flag = reader.Flag("MONETA_FLAG", fallback);

        // Assert
        Assert.Equal(expected, flag);
        Assert.Empty(reader.Problems);
    }

    [UnitFact]
    public void GivenAFlagThatIsNeitherTrueNorFalse_WhenRead_ThenItIsAProblem()
    {
        // Arrange
        var reader = With("MONETA_FLAG", "yes");

        // Act
        var flag = reader.Flag("MONETA_FLAG", false);

        // Assert
        Assert.False(flag);
        Assert.Equal("MONETA_FLAG is neither true nor false", Assert.Single(reader.Problems));
    }

    [UnitFact]
    public void GivenTheProcessEnvironment_WhenAReaderIsMadeFromIt_ThenItReadsTheEnvironment()
    {
        // Arrange
        var reader = SettingsReader.FromEnvironment();

        // Act
        var path = reader.Optional("PATH");

        // Assert
        Assert.Equal(Environment.GetEnvironmentVariable("PATH")?.Trim(), path);
    }
}
