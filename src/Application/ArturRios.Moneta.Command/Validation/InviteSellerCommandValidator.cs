using System.Net.Mail;
using ArturRios.Moneta.Command.Input;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Shared.Messages;
using FluentValidation;

namespace ArturRios.Moneta.Command.Validation;

public class InviteSellerCommandValidator : AbstractValidator<InviteSellerCommand>
{
    public InviteSellerCommandValidator()
    {
        RuleFor(command => command.Email)
            .Cascade(CascadeMode.Stop)
            .Must(email => !string.IsNullOrWhiteSpace(email)).WithMessage(SellerInvitationMessages.EmailRequired)
            .Must(IsAddress).WithMessage(SellerInvitationMessages.EmailInvalid);
    }

    /// <summary>
    ///     A bare address (no display name), no longer than RFC 5321 allows, with a dotted domain: what Hermes and
    ///     Heimdall both accept.
    /// </summary>
    public static bool IsAddress(string email)
    {
        var trimmed = email.Trim();

        return trimmed.Length <= SellerInvitation.EmailMaxLength
               && MailAddress.TryCreate(trimmed, out var address)
               && address.Address == trimmed
               && address.DisplayName.Length == 0
               && address.Host.Contains('.');
    }
}
