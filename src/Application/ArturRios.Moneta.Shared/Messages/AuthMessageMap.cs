using ArturRios.Util.Http;

namespace ArturRios.Moneta.Shared.Messages;

public static class AuthMessageMap
{
    public static readonly IReadOnlyDictionary<string, int> StatusCodes = new Dictionary<string, int>
    {
        [AuthMessages.SignedIn] = HttpStatusCodes.Ok,
        [AuthMessages.TwoFactorRequired] = HttpStatusCodes.Ok,
        [AuthMessages.CodeResent] = HttpStatusCodes.Ok,
        [AuthMessages.EmailRequired] = HttpStatusCodes.BadRequest,
        [AuthMessages.PasswordRequired] = HttpStatusCodes.BadRequest,
        [AuthMessages.ChallengeRequired] = HttpStatusCodes.BadRequest,
        [AuthMessages.CodeRequired] = HttpStatusCodes.BadRequest,
        [AuthMessages.IdTokenRequired] = HttpStatusCodes.BadRequest,
        [AuthMessages.InvalidRequest] = HttpStatusCodes.BadRequest,
        [AuthMessages.InvalidCredentials] = HttpStatusCodes.Unauthorized,
        [AuthMessages.TwoFactorRejected] = HttpStatusCodes.Unauthorized,
        [AuthMessages.GoogleRejected] = HttpStatusCodes.Unauthorized,
        [AuthMessages.GoogleNotAvailable] = HttpStatusCodes.Forbidden,
        [AuthMessages.AccountExists] = HttpStatusCodes.Conflict,
        [AuthMessages.NoAccess] = HttpStatusCodes.Forbidden,
        [AuthMessages.ProcessingRestricted] = HttpStatusCodes.Forbidden,
        [AuthMessages.TooManyAttempts] = HttpStatusCodes.TooManyRequests,
        [AuthMessages.SignInUnavailable] = HttpStatusCodes.ServiceUnavailable,
        [AuthMessages.PasswordRecoveryRequested] = HttpStatusCodes.Accepted,
        [AuthMessages.PasswordReset] = HttpStatusCodes.Ok,
        [AuthMessages.ResetTokenRequired] = HttpStatusCodes.BadRequest,
        [AuthMessages.PasswordRecoveryUnavailable] = HttpStatusCodes.ServiceUnavailable
    };
}
