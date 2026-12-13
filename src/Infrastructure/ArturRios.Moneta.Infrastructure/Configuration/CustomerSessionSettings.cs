namespace ArturRios.Moneta.Infrastructure.Configuration;

/// <summary>
///     Customer sessions (§3): the key Moneta signs their tokens with, the previous one still accepted during a
///     rotation, how long a session link works (FR-AU-10) and how long a session lasts without a request (FR-AU-11).
/// </summary>
public sealed record CustomerSessionSettings(
    string SigningKey,
    string? PreviousSigningKey,
    TimeSpan LinkLifetime,
    TimeSpan IdleTimeout)
{
    public const string SigningKeyVariable = "MONETA_CUSTOMER_SESSION_SIGNING_KEY";
    public const string PreviousSigningKeyVariable = "MONETA_CUSTOMER_SESSION_SIGNING_KEY_PREVIOUS";
    public const string LinkMinutesVariable = "MONETA_CUSTOMER_LINK_MINUTES";
    public const string IdleMinutesVariable = "MONETA_CUSTOMER_SESSION_IDLE_MINUTES";

    /// <summary>An HMAC key of 256 bits at least, as text.</summary>
    public const int MinimumKeyLength = 32;

    public static CustomerSessionSettings Read(SettingsReader settings) => new(
        settings.RequiredSecret(SigningKeyVariable, MinimumKeyLength),
        settings.OptionalSecret(PreviousSigningKeyVariable, MinimumKeyLength),
        TimeSpan.FromMinutes(settings.Number(LinkMinutesVariable, 15, 1, 60)),
        TimeSpan.FromMinutes(settings.Number(IdleMinutesVariable, 30, 5, 240)));
}
