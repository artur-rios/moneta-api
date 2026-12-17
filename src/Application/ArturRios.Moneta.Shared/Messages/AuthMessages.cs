namespace ArturRios.Moneta.Shared.Messages;

/// <summary>
///     The sign-in relay's messages (FR-AU-01). Heimdall's own refusals are translated into these, so the UI reads one
///     vocabulary whatever Heimdall words its answers.
/// </summary>
public static class AuthMessages
{
    public const string SignedIn = "Signed in.";
    public const string TwoFactorRequired = "Two-factor verification required.";
    public const string CodeResent = "If the challenge is still valid, a new code has been sent.";

    public const string EmailRequired = "Email is required.";
    public const string PasswordRequired = "Password is required.";
    public const string ChallengeRequired = "The two-factor challenge is required.";
    public const string CodeRequired = "A code or a recovery code is required.";
    public const string IdTokenRequired = "Google's ID token is required.";
    public const string InvalidRequest = "Heimdall could not read the sign-in.";

    public const string InvalidCredentials = "Invalid credentials.";
    public const string TwoFactorRejected = "The code is incorrect or already used, or the challenge expired. Sign in again.";
    public const string GoogleRejected = "Google sign-in failed.";
    public const string GoogleNotAvailable = "Google sign-in is not available for Moneta.";
    public const string AccountExists = "A person with this email already exists. Sign in with your password.";
    public const string NoAccess = "This account has no access to Moneta.";
    public const string ProcessingRestricted =
        "Your account's data processing is restricted, so Moneta cannot be used. Manage your account in Heimdall.";
    public const string TooManyAttempts = "Too many sign-in attempts. Try again later.";
    public const string SignInUnavailable = "Sign-in is unavailable right now. Try again later.";

    // FR-AU-15, FR-AU-16: password recovery (UC-45).
    public const string PasswordRecoveryRequested =
        "If the address has an account, a link to reset its password is on its way.";
    public const string PasswordReset = "Your password is set. Sign in with it.";
    public const string ResetTokenRequired = "The reset link's token is required.";
    public const string PasswordRecoveryUnavailable = "Password recovery is unavailable right now. Try again later.";
}
