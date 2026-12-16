using System.Net;
using ArturRios.Moneta.Infrastructure.Configuration;
using ArturRios.Moneta.Infrastructure.Tests.Support;
using ArturRios.Util.Test.Attributes;

namespace ArturRios.Moneta.Infrastructure.Tests.Configuration;

public class ServerSettingsTests
{
    [UnitFact]
    public void GivenTheRequiredSettings_WhenRead_ThenTheyAreValidWithTheDocumentedDefaults()
    {
        // Act
        var settings = TestSettings.Read(TestSettings.Valid());

        // Assert
        Assert.True(settings.IsValid, string.Join("; ", settings.Problems));
        Assert.Equal("Host=localhost;Database=moneta;Username=moneta;Password=unit-tests",
            settings.Database.ConnectionString);
        Assert.Equal(new Uri("https://moneta.test/"), settings.PublicAddresses.UiBaseUrl);
        Assert.Equal(new Uri("https://moneta-api.test/"), settings.PublicAddresses.ApiPublicUrl);
        Assert.True(settings.Scheduler.Enabled);
        Assert.Equal(TimeSpan.FromSeconds(60), settings.Scheduler.Interval);
        Assert.Equal(5, settings.BillingTiming.PixChargeDaysAhead);
        Assert.Equal(7, settings.BillingTiming.YearlyRenewalReminderDays);
        Assert.Equal(TimeSpan.FromSeconds(10), settings.Webhooks.Timeout);
        Assert.Equal(TimeSpan.FromHours(72), settings.Webhooks.RetryWindow);
        Assert.Equal(TimeSpan.FromHours(24), settings.Idempotency.Retention);
        Assert.Equal(TimeSpan.FromSeconds(10), settings.OutboundHttp.Timeout);
        Assert.Equal(1_048_576, settings.OutboundHttp.MaxResponseBytes);
        Assert.Equal("logs", settings.LogPath);
        Assert.Equal(TimeSpan.FromDays(30), settings.LogRetention);
        Assert.Equal(9464, settings.MetricsPort);
        Assert.Empty(settings.CorsOrigins);
    }

    [UnitFact]
    public void GivenEverySettingSet_WhenRead_ThenEachIsTaken()
    {
        // Arrange
        var values = TestSettings.Valid();
        values["MONETA_SCHEDULER_ENABLED"] = "false";
        values["MONETA_SCHEDULER_INTERVAL_SECONDS"] = "30";
        values["MONETA_PIX_CHARGE_DAYS_AHEAD"] = "3";
        values["MONETA_YEARLY_RENEWAL_REMINDER_DAYS"] = "14";
        values["MONETA_WEBHOOK_TIMEOUT_SECONDS"] = "5";
        values["MONETA_WEBHOOK_RETRY_HOURS"] = "48";
        values["MONETA_IDEMPOTENCY_RETENTION_HOURS"] = "36";
        values["MONETA_HTTP_TIMEOUT_SECONDS"] = "20";
        values["MONETA_HTTP_MAX_RESPONSE_BYTES"] = "2048";
        values["MONETA_LOG_PATH"] = "/var/log/moneta";
        values["MONETA_LOG_RETENTION_DAYS"] = "7";
        values["MONETA_METRICS_PORT"] = "0";
        values["MONETA_CORS_ORIGINS"] = "https://moneta.test, http://localhost:5000/";

        // Act
        var settings = TestSettings.Read(values);

        // Assert
        Assert.True(settings.IsValid, string.Join("; ", settings.Problems));
        Assert.False(settings.Scheduler.Enabled);
        Assert.Equal(TimeSpan.FromSeconds(30), settings.Scheduler.Interval);
        Assert.Equal(3, settings.BillingTiming.PixChargeDaysAhead);
        Assert.Equal(14, settings.BillingTiming.YearlyRenewalReminderDays);
        Assert.Equal(TimeSpan.FromSeconds(5), settings.Webhooks.Timeout);
        Assert.Equal(TimeSpan.FromHours(48), settings.Webhooks.RetryWindow);
        Assert.Equal(TimeSpan.FromHours(36), settings.Idempotency.Retention);
        Assert.Equal(TimeSpan.FromSeconds(20), settings.OutboundHttp.Timeout);
        Assert.Equal(2048, settings.OutboundHttp.MaxResponseBytes);
        Assert.Equal("/var/log/moneta", settings.LogPath);
        Assert.Equal(TimeSpan.FromDays(7), settings.LogRetention);
        Assert.Equal(0, settings.MetricsPort);
        Assert.Equal(["https://moneta.test", "http://localhost:5000"], settings.CorsOrigins);
    }

    [UnitFact]
    public void GivenNoSettings_WhenRead_ThenEveryRequiredOneIsNamed()
    {
        // Act
        var settings = TestSettings.Read(new Dictionary<string, string?>());

        // Assert
        Assert.False(settings.IsValid);
        Assert.Equal(
        [
            "MONETA_DATA_CONNECTIONSTRING is not set",
            "MONETA_DATA_DATABASETYPE is not set",
            "MONETA_SECRETS_KEY is not set",
            "MONETA_SECRETS_KEY_VERSION is not set",
            "MONETA_HEIMDALL_BASE_URL is not set",
            "MONETA_HEIMDALL_SCOPE_ID is not set",
            "MONETA_HEIMDALL_JWKS_URL is not set",
            "MONETA_HEIMDALL_TOKEN_ISSUER is not set",
            "MONETA_HEIMDALL_TOKEN_AUDIENCE is not set",
            "MONETA_HEIMDALL_APPLICATION_ID is not set",
            "MONETA_HEIMDALL_APPLICATION_SECRET is not set",
            "MONETA_CUSTOMER_SESSION_SIGNING_KEY is not set",
            "MONETA_HERMES_BASE_URL is not set",
            "MONETA_HERMES_API_KEY is not set",
            "MONETA_UI_BASE_URL is not set",
            "MONETA_API_PUBLIC_URL is not set"
        ], settings.Problems);
    }

    [UnitFact]
    public void GivenADatabaseOtherThanPostgreSql_WhenRead_ThenItIsAProblem()
    {
        // Act
        var settings = TestSettings.Read(TestSettings.ValidWith("MONETA_DATA_DATABASETYPE", "SqlServer"));

        // Assert
        Assert.Equal("MONETA_DATA_DATABASETYPE must be PostgreSql", Assert.Single(settings.Problems));
    }

    [UnitTheory]
    [InlineData("MONETA_IDEMPOTENCY_RETENTION_HOURS", "23")]
    [InlineData("MONETA_SCHEDULER_INTERVAL_SECONDS", "0")]
    [InlineData("MONETA_WEBHOOK_RETRY_HOURS", "0")]
    [InlineData("MONETA_HTTP_MAX_RESPONSE_BYTES", "10")]
    [InlineData("MONETA_METRICS_PORT", "70000")]
    public void GivenANumberOutOfItsRange_WhenRead_ThenItIsAProblem(string name, string value)
    {
        // Act
        var settings = TestSettings.Read(TestSettings.ValidWith(name, value));

        // Assert
        Assert.StartsWith($"{name} is not a whole number from ", Assert.Single(settings.Problems));
    }

    [UnitTheory]
    [InlineData("moneta.test")]
    [InlineData("https://moneta.test/path")]
    [InlineData("https://moneta.test/?query=1")]
    [InlineData("ftp://moneta.test")]
    public void GivenACorsEntryThatIsNotAnOrigin_WhenRead_ThenItIsAProblem(string entry)
    {
        // Act
        var settings = TestSettings.Read(TestSettings.ValidWith("MONETA_CORS_ORIGINS", entry));

        // Assert
        Assert.Equal("MONETA_CORS_ORIGINS holds an entry that is not an origin such as https://moneta.example",
            Assert.Single(settings.Problems));
    }

    [UnitFact]
    public void GivenAProblem_WhenEnsuredValid_ThenItThrowsNamingEveryProblem()
    {
        // Arrange
        var settings = TestSettings.Read(TestSettings.ValidWith("MONETA_UI_BASE_URL", null));

        // Act
        var exception = Assert.Throws<InvalidConfigurationException>(() => settings.EnsureValid());

        // Assert
        Assert.Equal(["MONETA_UI_BASE_URL is not set"], exception.Problems);
        Assert.Contains("MONETA_UI_BASE_URL is not set", exception.Message);
    }

    [UnitFact]
    public void GivenValidSettings_WhenEnsuredValid_ThenTheyAreReturned()
    {
        // Arrange
        var settings = TestSettings.Read(TestSettings.Valid());

        // Act
        var ensured = settings.EnsureValid();

        // Assert
        Assert.Same(settings, ensured);
    }

    [UnitFact]
    public void GivenTrustedProxies_WhenRead_ThenAddressesAndNetworksAreTakenApart()
    {
        // Act
        var settings = TestSettings.Read(TestSettings.ValidWith("MONETA_TRUSTED_PROXIES", "172.18.0.2, 10.0.0.0/8"));

        // Assert
        Assert.True(settings.IsValid, string.Join("; ", settings.Problems));
        Assert.Equal([IPAddress.Parse("172.18.0.2")], settings.TrustedProxies);
        Assert.Equal([System.Net.IPNetwork.Parse("10.0.0.0/8")], settings.TrustedNetworks);
    }

    [UnitTheory]
    [InlineData("proxy.internal")]
    [InlineData("10.0.0.0/99")]
    public void GivenATrustedProxyThatIsNeitherAnAddressNorANetwork_WhenRead_ThenItIsAProblem(string entry)
    {
        // Act
        var settings = TestSettings.Read(TestSettings.ValidWith("MONETA_TRUSTED_PROXIES", entry));

        // Assert
        Assert.Equal("MONETA_TRUSTED_PROXIES holds an entry that is neither an address nor a CIDR network",
            Assert.Single(settings.Problems));
    }

    [UnitFact]
    public void GivenHeimdallAndHermes_WhenRead_ThenTheirAddressesEndInASlash()
    {
        // Act
        var settings = TestSettings.Read(TestSettings.Valid());

        // Assert
        Assert.Equal(new Uri("http://heimdall.test/base/"), settings.Heimdall.BaseUrl);
        Assert.Equal(Guid.Parse(TestSettings.HeimdallScopeId), settings.Heimdall.ScopeId);
        Assert.Equal(Guid.Parse(TestSettings.HeimdallApplicationId), settings.Heimdall.ApplicationId);
        Assert.Null(settings.Heimdall.CallerKey);
        Assert.Equal(new Uri("http://hermes.test/"), settings.Hermes.BaseUrl);
    }

    [UnitTheory]
    [InlineData("billing@moneta.test")]
    [InlineData("not an address")]
    public void GivenTheRetiredSenderAddressStillSet_WhenRead_ThenItIsIgnored(string value)
    {
        // Hermes sends from the sender of the client the API key belongs to, so Moneta no longer reads one; an
        // environment that still sets the variable starts as before.

        // Act
        var settings = TestSettings.Read(TestSettings.ValidWith("MONETA_EMAIL_FROM_ADDRESS", value));

        // Assert
        Assert.True(settings.IsValid, string.Join("; ", settings.Problems));
    }

    [UnitTheory]
    [InlineData("true", true)]
    [InlineData("True", true)]
    [InlineData("false", false)]
    [InlineData(null, false)]
    public void GivenTheCloudflareSetting_WhenRead_ThenItSaysWhetherCloudflareIsInFront(string? value, bool expected)
    {
        // Act
        var settings = TestSettings.Read(TestSettings.ValidWith("MONETA_CLOUDFLARE_PROXIED", value));

        // Assert
        Assert.True(settings.IsValid, string.Join("; ", settings.Problems));
        Assert.Equal(expected, settings.BehindCloudflare);
    }

    [UnitFact]
    public void GivenACloudflareSettingThatIsNotABoolean_WhenRead_ThenItIsAProblem()
    {
        // Act
        var settings = TestSettings.Read(TestSettings.ValidWith("MONETA_CLOUDFLARE_PROXIED", "yes"));

        // Assert
        Assert.Equal("MONETA_CLOUDFLARE_PROXIED is neither true nor false", Assert.Single(settings.Problems));
    }

    [UnitFact]
    public void GivenTheCustomerSessionKeyAlone_WhenRead_ThenTheLinkAndIdleTimesAreTheDocumentedOnes()
    {
        // Act
        var sessions = TestSettings.Read(TestSettings.Valid()).CustomerSessions;

        // Assert
        Assert.Equal(TestSettings.CustomerSessionSigningKey, sessions.SigningKey);
        Assert.Null(sessions.PreviousSigningKey);
        Assert.Equal(TimeSpan.FromMinutes(15), sessions.LinkLifetime);
        Assert.Equal(TimeSpan.FromMinutes(30), sessions.IdleTimeout);
    }

    [UnitFact]
    public void GivenAShortCustomerSessionKey_WhenRead_ThenItIsAProblemWithoutTheValue()
    {
        // Act
        var settings = TestSettings.Read(TestSettings.ValidWith("MONETA_CUSTOMER_SESSION_SIGNING_KEY", "too-short"));

        // Assert
        var problem = Assert.Single(settings.Problems);
        Assert.StartsWith("MONETA_CUSTOMER_SESSION_SIGNING_KEY must be at least 32 characters", problem);
        Assert.DoesNotContain("too-short", problem);
    }
}
