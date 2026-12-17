using ArturRios.Moneta.Command.Input;
using ArturRios.Moneta.Shared.Messages;
using FluentValidation;

namespace ArturRios.Moneta.Command.Validation;

/// <summary>FR-AU-14: a name and a password, both required; their lengths and the password's rules are Heimdall's.</summary>
public class CreateInvitationAccountCommandValidator : AbstractValidator<CreateInvitationAccountCommand>
{
    public CreateInvitationAccountCommandValidator()
    {
        RuleFor(command => command.Name).Must(SignInCommandValidator.Present).WithMessage(InvitationMessages.NameRequired);
        RuleFor(command => command.Password).Must(SignInCommandValidator.Present)
            .WithMessage(AuthMessages.PasswordRequired);
    }
}
