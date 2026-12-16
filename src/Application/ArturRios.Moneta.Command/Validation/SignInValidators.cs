using ArturRios.Moneta.Command.Input;
using ArturRios.Moneta.Shared.Messages;
using FluentValidation;

namespace ArturRios.Moneta.Command.Validation;

public class SignInCommandValidator : AbstractValidator<SignInCommand>
{
    public SignInCommandValidator()
    {
        RuleFor(command => command.Email).Must(Present).WithMessage(AuthMessages.EmailRequired);
        RuleFor(command => command.Password).Must(Present).WithMessage(AuthMessages.PasswordRequired);
    }

    internal static bool Present(string? value) => !string.IsNullOrWhiteSpace(value);
}

public class VerifyTwoFactorCommandValidator : AbstractValidator<VerifyTwoFactorCommand>
{
    public VerifyTwoFactorCommandValidator()
    {
        RuleFor(command => command.ChallengeToken).Must(SignInCommandValidator.Present)
            .WithMessage(AuthMessages.ChallengeRequired);
        RuleFor(command => command)
            .Must(command => SignInCommandValidator.Present(command.Code) ||
                             SignInCommandValidator.Present(command.RecoveryCode))
            .WithMessage(AuthMessages.CodeRequired);
    }
}

public class ResendTwoFactorCodeCommandValidator : AbstractValidator<ResendTwoFactorCodeCommand>
{
    public ResendTwoFactorCodeCommandValidator() =>
        RuleFor(command => command.ChallengeToken).Must(SignInCommandValidator.Present)
            .WithMessage(AuthMessages.ChallengeRequired);
}

public class GoogleSignInCommandValidator : AbstractValidator<GoogleSignInCommand>
{
    public GoogleSignInCommandValidator() =>
        RuleFor(command => command.IdToken).Must(SignInCommandValidator.Present)
            .WithMessage(AuthMessages.IdTokenRequired);
}
