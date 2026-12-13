using ArturRios.Moneta.Command.Output;
using ArturRios.Moneta.Shared.Identity;
using ArturRios.Moneta.Shared.Messages;
using ArturRios.Moneta.Shared.Outbound;
using ArturRios.Output;

namespace ArturRios.Moneta.Command.Handlers;

/// <summary>
///     What the sign-in endpoints share (FR-AU-01): Heimdall's answer, translated into Moneta's messages, and a token
///     returned only once Moneta's own token reader trusts it, so the UI never holds one the API would refuse.
/// </summary>
internal static class SignInRelay
{
    /// <summary>The error for a Heimdall answer that is not a sign-in; <see langword="null" /> when it is one.</summary>
    public static string? ErrorOf<T>(ServiceResult<T> result, IReadOnlyDictionary<int, string>? refusals = null)
    {
        if (result.Failure != ServiceFailure.None)
        {
            return AuthMessages.SignInUnavailable;
        }

        if (result.IsSuccessStatus)
        {
            return null;
        }

        if (refusals is not null && refusals.TryGetValue(result.StatusCode, out var refusal))
        {
            return refusal;
        }

        return result.StatusCode switch
        {
            400 => AuthMessages.InvalidRequest,
            401 => AuthMessages.InvalidCredentials,
            429 => AuthMessages.TooManyAttempts,

            // 402: Heimdall's own account for Moneta is suspended; anything else is not a sign-in answer.
            _ => AuthMessages.SignInUnavailable
        };
    }

    /// <summary>The output for a sign-in Heimdall accepted: a challenge, or a token Moneta trusts.</summary>
    public static async Task<DataOutput<SignInCommandOutput?>> CompleteAsync(HeimdallSignIn? signIn,
        IHeimdallTokenReader reader, MemberProfiles profiles, CancellationToken cancellationToken)
    {
        var output = DataOutput<SignInCommandOutput?>.New;

        if (signIn is null)
        {
            return output.WithError(AuthMessages.SignInUnavailable);
        }

        if (signIn.ProcessingRestricted)
        {
            return output.WithError(AuthMessages.ProcessingRestricted);
        }

        if (signIn.RequiresTwoFactor)
        {
            return output.WithData(new SignInCommandOutput
            {
                RequiresTwoFactor = true,
                ChallengeToken = signIn.ChallengeToken,
                AvailableMethods = signIn.AvailableMethods
            }).WithMessage(AuthMessages.TwoFactorRequired);
        }

        if (string.IsNullOrEmpty(signIn.Token))
        {
            return output.WithError(AuthMessages.SignInUnavailable);
        }

        var reading = await reader.ReadAsync(signIn.Token, cancellationToken);

        if (reading is not { Trust: HeimdallTokenTrust.Trusted, Identity: { } identity })
        {
            return output.WithError(AuthMessages.NoAccess);
        }

        await profiles.CopyAsync(identity.IdentityId, signIn.Token, cancellationToken);

        return output.WithData(new SignInCommandOutput
        {
            Token = signIn.Token,
            ExpiresAt = signIn.ExpiresAt,
            Role = identity.Role == HeimdallRole.ScopeAdmin ? SignedInRole.PlatformAdmin : SignedInRole.Member
        }).WithMessage(AuthMessages.SignedIn);
    }
}
