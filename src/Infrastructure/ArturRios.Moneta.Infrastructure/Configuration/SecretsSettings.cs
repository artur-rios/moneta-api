namespace ArturRios.Moneta.Infrastructure.Configuration;

/// <summary>A master key and its version. The key is secret: never logged, never printed.</summary>
public sealed record SecretKey(int Version, byte[] Key)
{
    public const int Length = 32;
}

/// <summary>
///     The master keys secrets at rest are encrypted under (IR-07): the current one, and during a rotation the previous
///     one, which still decrypts what <c>--rotate-secrets</c> has not re-encrypted yet.
/// </summary>
public sealed record SecretsSettings(SecretKey Current, SecretKey? Previous)
{
    public const string KeyVariable = "MONETA_SECRETS_KEY";
    public const string KeyVersionVariable = "MONETA_SECRETS_KEY_VERSION";
    public const string PreviousKeyVariable = "MONETA_SECRETS_KEY_PREVIOUS";
    public const string PreviousKeyVersionVariable = "MONETA_SECRETS_KEY_PREVIOUS_VERSION";

    public static SecretsSettings Read(SettingsReader settings)
    {
        var currentKey = ReadKey(settings, KeyVariable, required: true) ?? new byte[SecretKey.Length];
        var current = new SecretKey(ReadVersion(settings, KeyVersionVariable, required: true) ?? 0, currentKey);

        var previousKey = ReadKey(settings, PreviousKeyVariable, required: false);
        var previousVersion = ReadVersion(settings, PreviousKeyVersionVariable, required: false);

        if (previousKey is not null && previousVersion is null && settings.Optional(PreviousKeyVersionVariable) is null)
        {
            settings.Problem(PreviousKeyVersionVariable, "is not set");
        }

        if (previousKey is null && previousVersion is not null && settings.Optional(PreviousKeyVariable) is null)
        {
            settings.Problem(PreviousKeyVariable, "is not set");
        }

        if (previousVersion is not null && previousVersion == current.Version)
        {
            settings.Problem(PreviousKeyVersionVariable, $"must differ from {KeyVersionVariable}");
        }

        var previous = previousKey is not null && previousVersion is not null
            ? new SecretKey(previousVersion.Value, previousKey)
            : null;

        return new SecretsSettings(current, previous);
    }

    private static byte[]? ReadKey(SettingsReader settings, string name, bool required)
    {
        var value = required ? settings.Required(name) : settings.Optional(name);

        if (string.IsNullOrEmpty(value))
        {
            return null;
        }

        var key = new byte[SecretKey.Length];

        if (Convert.TryFromBase64String(value, key, out var written) && written == SecretKey.Length)
        {
            return key;
        }

        settings.Problem(name, "is not a 256-bit key in base64");

        return null;
    }

    private static int? ReadVersion(SettingsReader settings, string name, bool required)
    {
        if (!required && settings.Optional(name) is null)
        {
            return null;
        }

        if (required && settings.Optional(name) is null)
        {
            settings.Required(name);

            return null;
        }

        return (int)settings.Number(name, 0, 1, int.MaxValue);
    }
}
