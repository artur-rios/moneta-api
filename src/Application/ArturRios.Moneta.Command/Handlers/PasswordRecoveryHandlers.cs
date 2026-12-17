using ArturRios.Mediator.Command.Interfaces;
using ArturRios.Moneta.Command.Input;
using ArturRios.Moneta.Command.Output;
using ArturRios.Moneta.Shared.Identity;
using ArturRios.Moneta.Shared.Messages;
using ArturRios.Moneta.Shared.Outbound;
using ArturRios.Output;
using FluentValidation;

namespace ArturRios.Moneta.Command.Handlers;

/// <summary>
///     <c>POST /api/auth/password-recovery</c> (FR-AU-15, UC-45): Heimdall's, in Moneta's scope, which mails the link
///     from Moneta's sender to moneta-ui's reset page. It answers the same for every address (AF-01), as Heimdall does,
///     and an address Heimdall cannot read is one of them; only a Heimdall that cannot be reached, or limits the caller,
///     says so, which tells nothing about the address.
/// </summary>
public class RequestPasswordRecoveryCommandHandler(
    IHeimdallClient heimdall,
    IValidator<RequestPasswordRecoveryCommand> validator)
    : ICommandHandlerAsync<RequestPasswordRecoveryCommand, PasswordCommandOutput>
{
    public async Task<DataOutput<PasswordCommandOutput?>> HandleAsync(RequestPasswordRecoveryCommand command,
        CancellationToken cancellationToken = default)
    {
        var output = DataOutput<PasswordCommandOutput?>.New;
        var validation = await validator.ValidateAsync(command, cancellationToken);

        if (!validation.IsValid)
        {
            return output.WithErrors(validation.Errors.Select(failure => failure.ErrorMessage));
        }

        var result = await heimdall.RequestPasswordRecoveryAsync(command.Email!.Trim(), cancellationToken);

        return result switch
        {
            { Failure: not ServiceFailure.None } => output.WithError(AuthMessages.PasswordRecoveryUnavailable),
            { StatusCode: 429 } => output.WithError(AuthMessages.TooManyAttempts),
            { StatusCode: >= 500 } => output.WithError(AuthMessages.PasswordRecoveryUnavailable),
            _ => output.WithData(new PasswordCommandOutput()).WithMessage(AuthMessages.PasswordRecoveryRequested)
        };
    }
}

/// <summary>
///     <c>POST /api/auth/password-reset</c> (FR-AU-16, UC-45): Heimdall's, whose refusals are named and disclose
///     nothing (an invalid, expired or used token, a password that breaks its rules), so they reach the page as they are.
/// </summary>
public class ResetPasswordCommandHandler(
    IHeimdallClient heimdall,
    IValidator<ResetPasswordCommand> validator) : ICommandHandlerAsync<ResetPasswordCommand, PasswordCommandOutput>
{
    public async Task<DataOutput<PasswordCommandOutput?>> HandleAsync(ResetPasswordCommand command,
        CancellationToken cancellationToken = default)
    {
        var output = DataOutput<PasswordCommandOutput?>.New;
        var validation = await validator.ValidateAsync(command, cancellationToken);

        if (!validation.IsValid)
        {
            return output.WithErrors(validation.Errors.Select(failure => failure.ErrorMessage));
        }

        var result = await heimdall.ResetPasswordAsync(command.Token!.Trim(), command.Password!, cancellationToken);

        return result switch
        {
            { Failure: ServiceFailure.None, IsSuccessStatus: true } =>
                output.WithData(new PasswordCommandOutput()).WithMessage(AuthMessages.PasswordReset),
            { Failure: ServiceFailure.None, StatusCode: 400, Body.Errors: { Count: > 0 } errors } =>
                output.WithErrors(errors),
            { Failure: ServiceFailure.None, StatusCode: 429 } => output.WithError(AuthMessages.TooManyAttempts),
            _ => output.WithError(AuthMessages.PasswordRecoveryUnavailable)
        };
    }
}
