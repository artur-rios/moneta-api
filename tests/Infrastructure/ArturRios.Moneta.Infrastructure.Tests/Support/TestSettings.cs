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

    public static Dictionary<string, string?> Valid() => new()
    {
        ["MONETA_SECRETS_KEY"] = SecretsKey,
        ["MONETA_SECRETS_KEY_VERSION"] = "2",
        ["MONETA_DATA_CONNECTIONSTRING"] = "Host=localhost;Database=moneta;Username=moneta;Password=unit-tests",
        ["MONETA_DATA_DATABASETYPE"] = "PostgreSql",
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
