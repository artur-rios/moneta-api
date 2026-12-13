using ArturRios.Moneta.Command.Input;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Shared.Messages;
using FluentValidation;

namespace ArturRios.Moneta.Command.Validation;

public class InviteMemberCommandValidator : AbstractValidator<InviteMemberCommand>
{
    public InviteMemberCommandValidator()
    {
        RuleFor(command => command.Email)
            .Cascade(CascadeMode.Stop)
            .Must(email => !string.IsNullOrWhiteSpace(email)).WithMessage(MemberInvitationMessages.EmailRequired)
            .Must(InviteSellerCommandValidator.IsAddress).WithMessage(MemberInvitationMessages.EmailInvalid);

        RuleFor(command => command.Role)
            .Cascade(CascadeMode.Stop)
            .Must(role => !string.IsNullOrWhiteSpace(role)).WithMessage(MemberInvitationMessages.RoleRequired)
            .Must(role => TryParse(role!, out _)).WithMessage(MemberInvitationMessages.RoleInvalid);
    }

    /// <summary>A role by name, in any case; never by number.</summary>
    public static bool TryParse(string role, out MemberRole parsed) =>
        Enum.TryParse(role.Trim(), ignoreCase: true, out parsed) && Enum.IsDefined(parsed) &&
        !int.TryParse(role, out _);
}
