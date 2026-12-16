using ArturRios.Mediator.Command;

namespace ArturRios.Moneta.Command.Input;

/// <summary><c>POST /api/auth/sign-in</c> (FR-AU-01): a member's or the platform admin's credentials, for Heimdall.</summary>
public class SignInCommand : BaseCommand
{
    public string Email { get; set; } = string.Empty;

    public string Password { get; set; } = string.Empty;
}

/// <summary><c>POST /api/auth/two-factor/verify</c>: completes a sign-in with a code, or a recovery code.</summary>
public class VerifyTwoFactorCommand : BaseCommand
{
    public string ChallengeToken { get; set; } = string.Empty;

    public string? Code { get; set; }

    public string? RecoveryCode { get; set; }
}

/// <summary><c>POST /api/auth/two-factor/resend</c>: emails the challenge's code again.</summary>
public class ResendTwoFactorCodeCommand : BaseCommand
{
    public string ChallengeToken { get; set; } = string.Empty;
}

/// <summary><c>POST /api/auth/google</c>: signs in with a Google ID token, in Moneta's scope.</summary>
public class GoogleSignInCommand : BaseCommand
{
    public string IdToken { get; set; } = string.Empty;

    public string? Nonce { get; set; }
}
