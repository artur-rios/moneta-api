using ArturRios.Moneta.Infrastructure.Configuration;

namespace ArturRios.Moneta.Infrastructure.Tests.Support;

/// <summary>A complete, valid set of settings, with obvious test values, to take away from or add to.</summary>
public static class TestSettings
{
    /// <summary>A 256-bit key in base64, for tests only.</summary>
    public static readonly string SecretsKey = Convert.ToBase64String(Enumerable.Range(1, 32).Select(i => (byte)i).ToArray());

    /// <summary>Another 256-bit key, the one a rotation moves away from.</summary>
    public static readonly string PreviousSecretsKey =
        Convert.ToBase64String(Enumerable.Range(101, 32).Select(i => (byte)i).ToArray());

    public const string HeimdallScopeId = "8d4a6f3e-1c2b-4f5a-9e7d-0a1b2c3d4e5f";
    public const string HeimdallApplicationId = "1b2c3d4e-5f60-4718-9a0b-c1d2e3f4a5b6";
    public const string HeimdallApplicationSecret = "unit-tests-heimdall-application-secret";
    public const string HermesApiKey = "unit-tests-hermes-api-key";
    public const string HeimdallJwksUrl = "http://heimdall.test/base/.well-known/jwks.json";
    public const string HeimdallIssuer = "heimdall-unit-tests";
    public const string HeimdallAudience = "heimdall-unit-tests-persons";
    public const string CustomerSessionSigningKey = "unit-tests-customer-session-signing-key-0001";

    public static Dictionary<string, string?> Valid() => new()
    {
        ["MONETA_SECRETS_KEY"] = SecretsKey,
        ["MONETA_SECRETS_KEY_VERSION"] = "2",
        ["MONETA_DATA_CONNECTIONSTRING"] = "Host=localhost;Database=moneta;Username=moneta;Password=unit-tests",
        ["MONETA_DATA_DATABASETYPE"] = "PostgreSql",
        ["MONETA_HEIMDALL_BASE_URL"] = "http://heimdall.test/base",
        ["MONETA_HEIMDALL_SCOPE_ID"] = HeimdallScopeId,
        ["MONETA_HEIMDALL_JWKS_URL"] = HeimdallJwksUrl,
        ["MONETA_HEIMDALL_TOKEN_ISSUER"] = HeimdallIssuer,
        ["MONETA_HEIMDALL_TOKEN_AUDIENCE"] = HeimdallAudience,
        ["MONETA_HEIMDALL_APPLICATION_ID"] = HeimdallApplicationId,
        ["MONETA_HEIMDALL_APPLICATION_SECRET"] = HeimdallApplicationSecret,
        ["MONETA_CUSTOMER_SESSION_SIGNING_KEY"] = CustomerSessionSigningKey,
        ["MONETA_HERMES_BASE_URL"] = "http://hermes.test",
        ["MONETA_HERMES_API_KEY"] = HermesApiKey,
        ["MONETA_EMAIL_FROM_ADDRESS"] = "billing@moneta.test",
        ["MONETA_UI_BASE_URL"] = "https://moneta.test/",
        ["MONETA_API_PUBLIC_URL"] = "https://moneta-api.test/"
    };

    public static SettingsReader Reader(IReadOnlyDictionary<string, string?> values) =>
        new(name => values.TryGetValue(name, out var value) ? value : null);

    public static ServerSettings Read(IReadOnlyDictionary<string, string?> values) => ServerSettings.Read(Reader(values));

    public static Dictionary<string, string?> ValidWith(string name, string? value)
    {
        var settings = Valid();
        settings[name] = value;

        return settings;
    }
}
