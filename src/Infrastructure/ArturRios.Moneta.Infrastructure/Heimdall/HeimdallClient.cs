using System.Net.Http.Headers;
using ArturRios.Moneta.Infrastructure.Configuration;
using ArturRios.Moneta.Infrastructure.Http;
using ArturRios.Moneta.Shared.Health;
using ArturRios.Moneta.Shared.Identity;
using ArturRios.Moneta.Shared.Outbound;
using Microsoft.Extensions.Logging;

namespace ArturRios.Moneta.Infrastructure.Heimdall;

/// <summary>
///     <see cref="IHeimdallClient" /> over the <see cref="HttpClient" /> its registration configures: Heimdall's address,
///     the outbound bounds, no redirect followed and no request logging (<c>AddInfrastructure</c>).
/// </summary>
public sealed class HeimdallClient(
    HttpClient http,
    HeimdallSettings settings,
    OutboundHttpSettings bounds,
    HeimdallApplicationTokens applicationTokens,
    ILogger<HeimdallClient> logger) : IHeimdallClient
{
    /// <summary>Heimdall's readiness probe: 200 when its database answers, 503 when it does not.</summary>
    public const string ReadinessPath = "healthcheck/ready";

    /// <summary>The shortest lifetime Heimdall gives a registration code: it is spent within the request anyway.</summary>
    public static readonly TimeSpan CodeLifetime = TimeSpan.FromHours(1);

    private readonly BoundedJsonSender _sender = new(http, bounds.MaxResponseBytes, "Heimdall", logger);

    public Guid ScopeId => settings.ScopeId;

    public async Task<string> CheckReadinessAsync(CancellationToken cancellationToken)
    {
        var result = await _sender.SendAsync<object>(HttpMethod.Get, ReadinessPath, null, "readiness probe",
            cancellationToken, readBody: false);

        return result switch
        {
            { IsSuccessStatus: true } => HealthStatuses.Healthy,

            // Heimdall answers but cannot work: up, without its database.
            { Failure: ServiceFailure.Unavailable, StatusCode: 503 } => HealthStatuses.Degraded,
            _ => HealthStatuses.Unhealthy
        };
    }

    public Task<ServiceResult<HeimdallAnswer<HeimdallSignIn>>> SignInAsync(string email, string password,
        bool inScope, CancellationToken cancellationToken) =>
        _sender.SendAsync<HeimdallAnswer<HeimdallSignIn>>(HttpMethod.Post, "api/auth/login",
            new { email, password, scopeId = inScope ? settings.ScopeId : (Guid?)null }, "sign-in", cancellationToken);

    public Task<ServiceResult<HeimdallAnswer<HeimdallSignIn>>> VerifyTwoFactorAsync(string challengeToken,
        string? code, string? recoveryCode, CancellationToken cancellationToken) =>
        _sender.SendAsync<HeimdallAnswer<HeimdallSignIn>>(HttpMethod.Post, "api/auth/2fa/verify",
            new { challengeToken, code, recoveryCode }, "two-factor verification", cancellationToken);

    public Task<ServiceResult<HeimdallAnswer<object>>> ResendTwoFactorCodeAsync(string challengeToken,
        CancellationToken cancellationToken) =>
        _sender.SendAsync<HeimdallAnswer<object>>(HttpMethod.Post, "api/auth/2fa/challenge/resend",
            new { challengeToken }, "two-factor code resend", cancellationToken);

    public Task<ServiceResult<HeimdallAnswer<HeimdallSignIn>>> SignInWithGoogleAsync(string idToken, string? nonce,
        CancellationToken cancellationToken) =>
        _sender.SendAsync<HeimdallAnswer<HeimdallSignIn>>(HttpMethod.Post, "api/auth/google",
            new { scopeId = settings.ScopeId, idToken, nonce }, "Google sign-in", cancellationToken);

    public Task<ServiceResult<HeimdallAnswer<HeimdallPerson>>> GetPersonAsync(Guid identityId, string accessToken,
        CancellationToken cancellationToken) =>
        _sender.SendAsync<HeimdallAnswer<HeimdallPerson>>(HttpMethod.Get, $"api/persons/{identityId}", null,
            "person lookup", cancellationToken,
            request => request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken));

    public Task<ServiceResult<HeimdallAnswer<object>>> RegisterAsync(string email, string name, string password,
        string invitationCode, CancellationToken cancellationToken) =>
        _sender.SendAsync<HeimdallAnswer<object>>(HttpMethod.Post, "api/auth/register",
            new { scopeId = settings.ScopeId, name, email, password, invitationCode }, "registration",
            cancellationToken);

    public Task<ServiceResult<HeimdallAnswer<object>>> RequestPasswordRecoveryAsync(string email,
        CancellationToken cancellationToken) =>
        _sender.SendAsync<HeimdallAnswer<object>>(HttpMethod.Post, "api/auth/password-recovery",
            new { email, scopeId = settings.ScopeId }, "password recovery", cancellationToken);

    public Task<ServiceResult<HeimdallAnswer<object>>> ResetPasswordAsync(string token, string password,
        CancellationToken cancellationToken) =>
        _sender.SendAsync<HeimdallAnswer<object>>(HttpMethod.Post, "api/auth/password-reset",
            new { token, password }, "password reset", cancellationToken);

    public async Task<RegistrationInvitationOutcome> SendRegistrationInvitationAsync(string email, TimeSpan lifetime,
        CancellationToken cancellationToken)
    {
        var (failure, sent) = await InviteAsync(
            new { emails = new[] { email }, lifetimeInSeconds = (int)lifetime.TotalSeconds }, cancellationToken);

        return failure switch
        {
            InvitationCodeOutcome.Refused => RegistrationInvitationOutcome.Refused,
            not null => RegistrationInvitationOutcome.Unavailable,
            _ => OutcomeOf(sent!.Outcome)
        };
    }

    public async Task<InvitationCodeResult> RequestInvitationCodeAsync(string email,
        CancellationToken cancellationToken)
    {
        var (failure, sent) = await InviteAsync(
            new { emails = new[] { email }, lifetimeInSeconds = (int)CodeLifetime.TotalSeconds, delivery = "caller" },
            cancellationToken);

        if (failure is { } refusedOrUnavailable)
        {
            return new InvitationCodeResult(refusedOrUnavailable, null);
        }

        // CoolingDown cannot happen with caller delivery, and a "Sent" with no code is a Heimdall that mailed it.
        return sent!.Outcome switch
        {
            "Sent" when sent.Code is { Length: > 0 } code => new InvitationCodeResult(InvitationCodeOutcome.Issued, code),
            "AlreadyRegistered" => new InvitationCodeResult(InvitationCodeOutcome.AlreadyRegistered, null),
            "Invalid" => new InvitationCodeResult(InvitationCodeOutcome.InvalidAddress, null),
            _ => new InvitationCodeResult(InvitationCodeOutcome.Unavailable, null)
        };
    }

    /// <summary>
    ///     Sends one registration invitation with Moneta's application token: Heimdall's result for the address, or why
    ///     there is none.
    /// </summary>
    /// <remarks>
    ///     A cached token Heimdall no longer accepts (401) is dropped, and the invitation sent once more with a new one.
    ///     A 429 is a wait, not a refusal; any other 4xx is a refusal only Heimdall's configuration fixes: the
    ///     application not allowed to send invitations (403), the scope not taking them (409), and so on. The answer
    ///     body, which may carry a code, is never logged.
    /// </remarks>
    private async Task<(InvitationCodeOutcome? Failure, InvitationResult? Result)> InviteAsync(object payload,
        CancellationToken cancellationToken)
    {
        for (var attempt = 0; ; attempt++)
        {
            var token = await applicationTokens.GetAsync(IssueApplicationTokenAsync, cancellationToken);

            if (token.Value is null)
            {
                return (token.Failure, null);
            }

            var result = await _sender.SendAsync<HeimdallAnswer<InvitationResults>>(HttpMethod.Post,
                $"api/scopes/{settings.ScopeId}/registration-invitations", payload, "registration invitation",
                cancellationToken,
                request => request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token.Value));

            if (result.Failure != ServiceFailure.None || result.StatusCode == 429)
            {
                return (InvitationCodeOutcome.Unavailable, null);
            }

            if (result.StatusCode == 401 && attempt == 0)
            {
                applicationTokens.Invalidate(token.Value);
                continue;
            }

            if (!result.IsSuccessStatus)
            {
                logger.LogWarning("Heimdall refused a registration invitation: HTTP {Status}", result.StatusCode);
                return (InvitationCodeOutcome.Refused, null);
            }

            return result.Body?.Data?.Results is [var sent, ..]
                ? (null, sent)
                : (InvitationCodeOutcome.Unavailable, null);
        }
    }

    private async Task<IssuedApplicationToken> IssueApplicationTokenAsync(CancellationToken cancellationToken)
    {
        var result = await _sender.SendAsync<HeimdallAnswer<ApplicationToken>>(HttpMethod.Post,
            "api/applications/token",
            new { applicationId = settings.ApplicationId, scopeId = settings.ScopeId, secret = settings.ApplicationSecret },
            "application token", cancellationToken);

        if (result.Failure != ServiceFailure.None || result.StatusCode == 429)
        {
            return IssuedApplicationToken.Failed(InvitationCodeOutcome.Unavailable);
        }

        if (result is { IsSuccessStatus: true, Body.Data: { Token: { Length: > 0 } value, ExpiresAt: var expiresAt } })
        {
            return new IssuedApplicationToken(value, expiresAt, InvitationCodeOutcome.Issued);
        }

        logger.LogWarning("Heimdall did not issue Moneta's application token: HTTP {Status}", result.StatusCode);

        return IssuedApplicationToken.Failed(result.IsSuccessStatus
            ? InvitationCodeOutcome.Unavailable
            : InvitationCodeOutcome.Refused);
    }

    // CoolingDown: the address was sent a code minutes ago, which still works.
    private static RegistrationInvitationOutcome OutcomeOf(string? outcome) => outcome switch
    {
        "Sent" or "CoolingDown" => RegistrationInvitationOutcome.Sent,
        "AlreadyRegistered" => RegistrationInvitationOutcome.AlreadyRegistered,
        "Invalid" => RegistrationInvitationOutcome.InvalidAddress,
        _ => RegistrationInvitationOutcome.Unavailable
    };

    private sealed record ApplicationToken(string? Token, DateTimeOffset ExpiresAt);

    private sealed record InvitationResults(IReadOnlyList<InvitationResult>? Results);

    private sealed record InvitationResult(string? Email, string? Outcome, string? Code)
    {
        public override string ToString() => $"InvitationResult {{ Outcome = {Outcome} }}";
    }

    /// <summary>One bounded request to Heimdall, for the calls the identity use cases add.</summary>
    public Task<ServiceResult<TResponse>> SendAsync<TResponse>(HttpMethod method, string path, object? payload,
        string operation, CancellationToken cancellationToken, Action<HttpRequestMessage>? prepare = null) =>
        _sender.SendAsync<TResponse>(method, path, payload, operation, cancellationToken, prepare);
}
