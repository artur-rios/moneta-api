using ArturRios.Moneta.WebApi.Tests.Support;
using ArturRios.Util.Test.Attributes;

namespace ArturRios.Moneta.WebApi.Tests.Configuration;

public class ProgramTests(FunctionalFixture fixture) : FunctionalTest(fixture)
{
    private readonly StringWriter _output = new();
    private readonly StringWriter _error = new();

    private int Run(params string[] args) => Program.Run(args, _output, _error);

    [FunctionalFact]
    public void GivenEveryRequiredSetting_WhenTheConfigurationIsValidated_ThenItExitsZero()
    {
        // Act
        var exitCode = Run(Program.ValidateConfigurationFlag);

        // Assert
        Assert.Equal(0, exitCode);
        Assert.Equal("The configuration is valid.", _output.ToString().Trim());
        Assert.Empty(_error.ToString());
    }

    [FunctionalFact]
    public void GivenMissingSettings_WhenTheConfigurationIsValidated_ThenItExitsOneNamingEachOneButNoValue()
    {
        // Arrange
        Env.Unset("MONETA_UI_BASE_URL", "MONETA_API_PUBLIC_URL");
        Env.Set("MONETA_DATA_DATABASETYPE", "MySql");

        // Act
        var exitCode = Run(Program.ValidateConfigurationFlag);

        // Assert
        Assert.Equal(1, exitCode);
        Assert.Equal(
        [
            "The configuration is invalid; the server will not start:",
            "  - MONETA_DATA_DATABASETYPE must be PostgreSql",
            "  - MONETA_UI_BASE_URL is not set",
            "  - MONETA_API_PUBLIC_URL is not set"
        ], _error.ToString().TrimEnd().Split(Environment.NewLine));
        Assert.DoesNotContain(Fixture.ConnectionString, _output + _error.ToString());
    }

    [FunctionalFact]
    public void GivenAMissingSetting_WhenTheServerStarts_ThenItRefusesToRun()
    {
        // Arrange
        Env.Unset("MONETA_API_PUBLIC_URL");

        // Act
        var starting = () => StartServer();

        // Assert
        Assert.ThrowsAny<Exception>(starting);
    }

    [FunctionalFact]
    public void GivenAMissingSetting_WhenRunAsTheServer_ThenItExitsOneNamingIt()
    {
        // Arrange
        Env.Unset("MONETA_UI_BASE_URL");

        // Act
        var exitCode = Run("--environment", "local");

        // Assert
        Assert.Equal(1, exitCode);
        Assert.Contains("  - MONETA_UI_BASE_URL is not set", _error.ToString());
    }

    [FunctionalFact]
    public void GivenValidSettings_WhenTheServerStarts_ThenItAnswers()
    {
        // Arrange
        using var host = StartServer();

        // Act
        var response = host.Client.GetAsync("/no-such-route", Token).GetAwaiter().GetResult();

        // Assert
        Assert.Equal(System.Net.HttpStatusCode.NotFound, response.StatusCode);
    }

    [FunctionalFact]
    public void GivenAMigratedDatabase_WhenMigratedAgain_ThenNothingIsAppliedAndItExitsZero()
    {
        // Act
        var exitCode = Run(Program.MigrateFlag);

        // Assert
        Assert.Equal(0, exitCode);
        Assert.Equal("The database is up to date; no migration to apply.", _output.ToString().Trim());
    }

    [FunctionalFact]
    public void GivenNoDatabaseSettings_WhenMigrating_ThenItExitsOneNamingThem()
    {
        // Arrange
        Env.Unset("MONETA_DATA_CONNECTIONSTRING");
        Env.Set("MONETA_DATA_DATABASETYPE", "MySql");

        // Act
        var exitCode = Run(Program.MigrateFlag);

        // Assert
        Assert.Equal(1, exitCode);
        Assert.Contains("MONETA_DATA_CONNECTIONSTRING is not set", _error.ToString());
        Assert.Contains("MONETA_DATA_DATABASETYPE must be PostgreSql", _error.ToString());
    }

    [FunctionalFact]
    public void GivenADatabaseThatCannotBeReached_WhenMigrating_ThenItExitsOneWithoutPrintingTheConnectionString()
    {
        // Arrange
        const string password = "functional-unreachable-password";
        Env.Set("MONETA_DATA_CONNECTIONSTRING",
            $"Host=127.0.0.1;Port=1;Database=moneta;Username=moneta;Password={password};Timeout=2");

        // Act
        var exitCode = Run(Program.MigrateFlag);

        // Assert
        Assert.Equal(1, exitCode);
        Assert.StartsWith("Could not apply the migrations:", _error.ToString());
        Assert.DoesNotContain(password, _error.ToString());
    }

    [FunctionalFact]
    public void GivenNoStoredSecret_WhenSecretsAreRotated_ThenItReportsNothingRemainsAndExitsZero()
    {
        // Act
        var exitCode = Run(Program.RotateSecretsFlag);

        // Assert
        Assert.Equal(0, exitCode);
        Assert.Equal("Re-encrypted 0 secret(s) under key version 1; 0 remain under older versions.",
            _output.ToString().Trim());
    }

    [FunctionalFact]
    public void GivenAnUnusableMasterKey_WhenSecretsAreRotated_ThenItExitsOneNamingItButNotItsValue()
    {
        // Arrange
        const string key = "AAECAwQFBgcICQoLDA0ODw==";
        Env.Set("MONETA_SECRETS_KEY", key);

        // Act
        var exitCode = Run(Program.RotateSecretsFlag);

        // Assert
        Assert.Equal(1, exitCode);
        Assert.Contains("  - MONETA_SECRETS_KEY is not a 256-bit key in base64", _error.ToString());
        Assert.DoesNotContain(key, _output + _error.ToString());
        Assert.DoesNotContain(FunctionalFixture.SecretsKey, _output + _error.ToString());
    }
}
