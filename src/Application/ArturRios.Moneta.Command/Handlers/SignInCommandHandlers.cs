using ArturRios.Mediator.Command.Interfaces;
using ArturRios.Moneta.Command.Input;
using ArturRios.Moneta.Command.Output;
using ArturRios.Moneta.Shared.Identity;
using ArturRios.Moneta.Shared.Messages;
using ArturRios.Output;
using FluentValidation;

namespace ArturRios.Moneta.Command.Handlers;

/// <summary>
///     <c>POST /api/auth/sign-in</c> (FR-AU-01): one form for members and the platform admin. Heimdall finds the Users of
///     a scope only when asked with the scope, and its admins only without one, so a sign-in it refuses in Moneta's
///     scope is tried once more as an admin's.
/// </summary>
public class SignInCommandHandler(
    IHeimdallClient heimdall,
    IHeimdallTokenReader reader,
    MemberProfiles profiles,
    IValidator<SignInCommand> validator) : ICommandHandlerAsync<SignInCommand, SignInCommandOutput>
{
    public async Task<DataOutput<SignInCommandOutput?>> HandleAsync(SignInCommand command,
        CancellationToken cancellationToken = default)
    {
        var validation = await validator.ValidateAsync(command, cancellationToken);

        if (!validation.IsValid)
        {
            return DataOutput<SignInCommandOutput?>.New.WithErrors(validation.Errors.Select(failure => failure.ErrorMessage));
        }

        var email = command.Email.Trim();
        var result = await heimdall.SignInAsync(email, command.Password, true, cancellationToken);

        if (result is { Failure: Shared.Outbound.ServiceFailure.None, StatusCode: 401 })
        {
            result = await heimdall.SignInAsync(email, command.Password, false, cancellationToken);
        }

        return SignInRelay.ErrorOf(result) is { } error
            ? DataOutput<SignInCommandOutput?>.New.WithError(error)
            : await SignInRelay.CompleteAsync(result.Body?.Data, reader, profiles, cancellationToken);
    }
}

/// <summary><c>POST /api/auth/two-factor/verify</c>: completes a sign-in Heimdall challenged.</summary>
public class VerifyTwoFactorCommandHandler(
    IHeimdallClient heimdall,
    IHeimdallTokenReader reader,
    MemberProfiles profiles,
    IValidator<VerifyTwoFactorCommand> validator) : ICommandHandlerAsync<VerifyTwoFactorCommand, SignInCommandOutput>
{
    private static readonly Dictionary<int, string> s_refusals = new()
    {
        [400] = AuthMessages.TwoFactorRejected,
        [401] = AuthMessages.TwoFactorRejected
    };

    public async Task<DataOutput<SignInCommandOutput?>> HandleAsync(VerifyTwoFactorCommand command,
        CancellationToken cancellationToken = default)
    {
        var validation = await validator.ValidateAsync(command, cancellationToken);

        if (!validation.IsValid)
        {
            return DataOutput<SignInCommandOutput?>.New.WithErrors(validation.Errors.Select(failure => failure.ErrorMessage));
        }

        var result = await heimdall.VerifyTwoFactorAsync(command.ChallengeToken, Blank(command.Code),
            Blank(command.RecoveryCode), cancellationToken);

        return SignInRelay.ErrorOf(result, s_refusals) is { } error
            ? DataOutput<SignInCommandOutput?>.New.WithError(error)
            : await SignInRelay.CompleteAsync(result.Body?.Data, reader, profiles, cancellationToken);
    }

    private static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

/// <summary><c>POST /api/auth/two-factor/resend</c>.</summary>
public class ResendTwoFactorCodeCommandHandler(
    IHeimdallClient heimdall,
    IValidator<ResendTwoFactorCodeCommand> validator)
    : ICommandHandlerAsync<ResendTwoFactorCodeCommand, ResendTwoFactorCodeCommandOutput>
{
    private static readonly Dictionary<int, string> s_refusals = new()
    {
        [400] = AuthMessages.TwoFactorRejected,
        [401] = AuthMessages.TwoFactorRejected
    };

    public async Task<DataOutput<ResendTwoFactorCodeCommandOutput?>> HandleAsync(ResendTwoFactorCodeCommand command,
        CancellationToken cancellationToken = default)
    {
        var output = DataOutput<ResendTwoFactorCodeCommandOutput?>.New;
        var validation = await validator.ValidateAsync(command, cancellationToken);

        if (!validation.IsValid)
        {
            return output.WithErrors(validation.Errors.Select(failure => failure.ErrorMessage));
        }

        var result = await heimdall.ResendTwoFactorCodeAsync(command.ChallengeToken, cancellationToken);

        return SignInRelay.ErrorOf(result, s_refusals) is { } error
            ? output.WithError(error)
            : output.WithData(new ResendTwoFactorCodeCommandOutput()).WithMessage(AuthMessages.CodeResent);
    }
}

/// <summary><c>POST /api/auth/google</c>: Google sign-in, in Moneta's scope.</summary>
public class GoogleSignInCommandHandler(
    IHeimdallClient heimdall,
    IHeimdallTokenReader reader,
    MemberProfiles profiles,
    IValidator<GoogleSignInCommand> validator) : ICommandHandlerAsync<GoogleSignInCommand, SignInCommandOutput>
{
    private static readonly Dictionary<int, string> s_refusals = new()
    {
        [401] = AuthMessages.GoogleRejected,
        [403] = AuthMessages.GoogleNotAvailable,
        [409] = AuthMessages.AccountExists
    };

    public async Task<DataOutput<SignInCommandOutput?>> HandleAsync(GoogleSignInCommand command,
        CancellationToken cancellationToken = default)
    {
        var validation = await validator.ValidateAsync(command, cancellationToken);

        if (!validation.IsValid)
        {
            return DataOutput<SignInCommandOutput?>.New.WithErrors(validation.Errors.Select(failure => failure.ErrorMessage));
        }

        var result = await heimdall.SignInWithGoogleAsync(command.IdToken, command.Nonce, cancellationToken);

        return SignInRelay.ErrorOf(result, s_refusals) is { } error
            ? DataOutput<SignInCommandOutput?>.New.WithError(error)
            : await SignInRelay.CompleteAsync(result.Body?.Data, reader, profiles, cancellationToken);
    }
}
