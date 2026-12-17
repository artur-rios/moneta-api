using ArturRios.Moneta.Command.Input;
using ArturRios.Moneta.Shared.Messages;
using FluentValidation;

namespace ArturRios.Moneta.Command.Validation;

/// <summary>An address, required; whether it is one, and has an account, is never said (UC-45 AF-01).</summary>
public class RequestPasswordRecoveryCommandValidator : AbstractValidator<RequestPasswordRecoveryCommand>
{
    public RequestPasswordRecoveryCommandValidator() =>
        RuleFor(command => command.Email).Must(SignInCommandValidator.Present).WithMessage(AuthMessages.EmailRequired);
}

/// <summary>The token and the new password, required; the password's rules are Heimdall's (UC-45 AF-03).</summary>
public class ResetPasswordCommandValidator : AbstractValidator<ResetPasswordCommand>
{
    public ResetPasswordCommandValidator()
    {
        RuleFor(command => command.Token).Must(SignInCommandValidator.Present)
            .WithMessage(AuthMessages.ResetTokenRequired);
        RuleFor(command => command.Password).Must(SignInCommandValidator.Present)
            .WithMessage(AuthMessages.PasswordRequired);
    }
}
