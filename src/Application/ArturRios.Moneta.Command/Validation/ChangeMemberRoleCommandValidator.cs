using ArturRios.Moneta.Command.Input;
using ArturRios.Moneta.Shared.Messages;
using FluentValidation;

namespace ArturRios.Moneta.Command.Validation;

public class ChangeMemberRoleCommandValidator : AbstractValidator<ChangeMemberRoleCommand>
{
    public ChangeMemberRoleCommandValidator() =>
        RuleFor(command => command.Role)
            .Cascade(CascadeMode.Stop)
            .Must(role => !string.IsNullOrWhiteSpace(role)).WithMessage(MemberMessages.RoleRequired)
            .Must(role => InviteMemberCommandValidator.TryParse(role!, out _)).WithMessage(MemberMessages.RoleInvalid);
}
