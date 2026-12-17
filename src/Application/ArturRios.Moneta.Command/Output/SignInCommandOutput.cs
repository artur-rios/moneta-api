using System.Text.Json.Serialization;
using ArturRios.Mediator.Command;

namespace ArturRios.Moneta.Command.Output;

/// <summary>Who signed in: the UI shows the platform pages to the platform admin alone (UC-01 AF-02).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<SignedInRole>))]
public enum SignedInRole
{
    Member,
    PlatformAdmin
}

/// <summary>
///     A relayed sign-in: Heimdall's access token, or the second-factor challenge to answer first. Heimdall's tokens
///     last an hour and cannot be refreshed: the UI signs in again when one expires.
/// </summary>
public class SignInCommandOutput : CommandOutput
{
    public string? Token { get; init; }

    public DateTimeOffset? ExpiresAt { get; init; }

    public SignedInRole? Role { get; init; }

    public bool RequiresTwoFactor { get; init; }

    public string? ChallengeToken { get; init; }

    public IReadOnlyList<string>? AvailableMethods { get; init; }
}

/// <summary>A resent two-factor code: nothing to read beyond the message.</summary>
public class ResendTwoFactorCodeCommandOutput : CommandOutput;

/// <summary>A password recovery requested, or a password reset: nothing to read beyond the message.</summary>
public class PasswordCommandOutput : CommandOutput;
