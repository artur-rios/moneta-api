using ArturRios.Moneta.Command.Input;
using ArturRios.Moneta.Domain;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Shared.Messages;
using FluentValidation;

namespace ArturRios.Moneta.Command.Validation;

/// <summary>UC-02 AF-05: a name of at most 100 characters and a known country code, both required.</summary>
public class AcceptSellerInvitationCommandValidator : AbstractValidator<AcceptSellerInvitationCommand>
{
    public AcceptSellerInvitationCommandValidator()
    {
        RuleFor(command => command.Name)
            .Cascade(CascadeMode.Stop)
            .Must(name => !string.IsNullOrWhiteSpace(name)).WithMessage(InvitationMessages.NameRequired)
            .Must(name => name!.Trim().Length <= Seller.NameMaxLength).WithMessage(InvitationMessages.NameTooLong);

        RuleFor(command => command.Country)
            .Cascade(CascadeMode.Stop)
            .Must(country => !string.IsNullOrWhiteSpace(country)).WithMessage(InvitationMessages.CountryRequired)
            .Must(country => Countries.IsKnown(country!.Trim().ToUpperInvariant()))
            .WithMessage(InvitationMessages.CountryUnknown);
    }
}
