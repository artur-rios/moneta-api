using ArturRios.Moneta.Shared.Outbound;

namespace ArturRios.Moneta.Shared.Identity;

/// <summary>
///     Heimdall, through one typed client (IR-06). The identity use cases add the calls they make; every one is bounded
///     in size and time, follows no redirect, never logs a body, and fails closed.
/// </summary>
public interface IHeimdallClient
{
    /// <summary>Moneta's scope in Heimdall.</summary>
    Guid ScopeId { get; }

    /// <summary>Heimdall's readiness, as a <c>HealthStatuses</c> value, for the detailed health check.</summary>
    Task<string> CheckReadinessAsync(CancellationToken cancellationToken);

    /// <summary>
    ///     Heimdall's <c>POST /api/auth/login</c> (FR-AU-01): in Moneta's scope when <paramref name="inScope" />, else as
    ///     an admin, whom Heimdall finds only without a scope.
    /// </summary>
    Task<ServiceResult<HeimdallAnswer<HeimdallSignIn>>> SignInAsync(string email, string password, bool inScope,
        CancellationToken cancellationToken);

    /// <summary>Heimdall's <c>POST /api/auth/2fa/verify</c>: completes a sign-in that asked for a second factor.</summary>
    Task<ServiceResult<HeimdallAnswer<HeimdallSignIn>>> VerifyTwoFactorAsync(string challengeToken, string? code,
        string? recoveryCode, CancellationToken cancellationToken);

    /// <summary>Heimdall's <c>POST /api/auth/2fa/challenge/resend</c>: emails the challenge's code again.</summary>
    Task<ServiceResult<HeimdallAnswer<object>>> ResendTwoFactorCodeAsync(string challengeToken,
        CancellationToken cancellationToken);

    /// <summary>Heimdall's <c>POST /api/auth/google</c>, in Moneta's scope.</summary>
    Task<ServiceResult<HeimdallAnswer<HeimdallSignIn>>> SignInWithGoogleAsync(string idToken, string? nonce,
        CancellationToken cancellationToken);

    /// <summary>
    ///     Heimdall's <c>GET /api/persons/{id}</c>, with the person's own <paramref name="accessToken" />: a person may
    ///     read their own record, and Heimdall's tokens carry no email (FR-PL-06, FR-PL-08).
    /// </summary>
    Task<ServiceResult<HeimdallAnswer<HeimdallPerson>>> GetPersonAsync(Guid identityId, string accessToken,
        CancellationToken cancellationToken);

    /// <summary>
    ///     Asks Heimdall to invite <paramref name="email" /> to register in Moneta's scope (FR-PL-02), with Moneta's
    ///     application token, for <paramref name="lifetime" />.
    /// </summary>
    Task<RegistrationInvitationOutcome> SendRegistrationInvitationAsync(string email, TimeSpan lifetime,
        CancellationToken cancellationToken);

    /// <summary>
    ///     Asks Heimdall, with Moneta's application token, for a one-hour registration code for <paramref name="email" />
    ///     in Moneta's scope, delivered to Moneta instead of mailed (FR-AU-14). The code is for one request: spend it at
    ///     once with <see cref="RegisterAsync" />, and never store or log it.
    /// </summary>
    Task<InvitationCodeResult> RequestInvitationCodeAsync(string email, CancellationToken cancellationToken);

    /// <summary>Heimdall's <c>POST /api/auth/register</c> in Moneta's scope, with a code from <see cref="RequestInvitationCodeAsync" />.</summary>
    Task<ServiceResult<HeimdallAnswer<object>>> RegisterAsync(string email, string name, string password,
        string invitationCode, CancellationToken cancellationToken);

    /// <summary>Heimdall's <c>POST /api/auth/password-recovery</c> in Moneta's scope (FR-AU-15).</summary>
    Task<ServiceResult<HeimdallAnswer<object>>> RequestPasswordRecoveryAsync(string email,
        CancellationToken cancellationToken);

    /// <summary>Heimdall's <c>POST /api/auth/password-reset</c> (FR-AU-16).</summary>
    Task<ServiceResult<HeimdallAnswer<object>>> ResetPasswordAsync(string token, string password,
        CancellationToken cancellationToken);
}

/// <summary>A registration code Heimdall gave Moneta, or why it gave none. <see cref="Code" /> only with <see cref="InvitationCodeOutcome.Issued" />.</summary>
public sealed record InvitationCodeResult(InvitationCodeOutcome Outcome, string? Code)
{
    /// <summary>The code is a secret: it never appears in a log line or an exception message through this record.</summary>
    public override string ToString() => $"InvitationCodeResult {{ Outcome = {Outcome} }}";
}

/// <summary>What became of a request for a registration code.</summary>
public enum InvitationCodeOutcome
{
    /// <summary>Heimdall gave the code.</summary>
    Issued,

    /// <summary>The address already has an account in Moneta's scope.</summary>
    AlreadyRegistered,

    /// <summary>Heimdall does not take the address for one.</summary>
    InvalidAddress,

    /// <summary>
    ///     Heimdall answered, and refused: Moneta's application may not send invitations, its credentials were not
    ///     accepted, or the scope does not take invitations. Only Heimdall's configuration fixes it.
    /// </summary>
    Refused,

    /// <summary>Heimdall could not be reached, failed, asked to wait, or answered without a code.</summary>
    Unavailable
}

/// <summary>Heimdall's answer envelope, as its endpoints send it.</summary>
public sealed record HeimdallAnswer<T>(T? Data, IReadOnlyList<string>? Messages, IReadOnlyList<string>? Errors);

/// <summary>A sign-in's answer: a token, or a second-factor challenge.</summary>
public sealed record HeimdallSignIn(
    string? Token,
    DateTimeOffset? ExpiresAt,
    bool RequiresTwoFactor,
    string? ChallengeToken,
    IReadOnlyList<string>? AvailableMethods,
    bool ProcessingRestricted);

/// <summary>A person's record, as Heimdall shows it to the person: the fields Moneta copies.</summary>
public sealed record HeimdallPerson(Guid Id, string? Name, string? Email);

/// <summary>What became of a registration invitation sent through Heimdall.</summary>
public enum RegistrationInvitationOutcome
{
    /// <summary>Heimdall emailed the address an invitation code (or did so minutes ago, and is cooling down).</summary>
    Sent,

    /// <summary>The address already has an account in Moneta's scope.</summary>
    AlreadyRegistered,

    /// <summary>Heimdall does not take the address for one.</summary>
    InvalidAddress,

    /// <summary>
    ///     Heimdall answered, and refused: Moneta's application is not allowed to send invitations, its credentials were
    ///     not accepted, or the scope does not take invitations. Only Heimdall's configuration fixes it.
    /// </summary>
    Refused,

    /// <summary>Heimdall could not be reached, failed, or asked to wait: worth trying again later.</summary>
    Unavailable
}
