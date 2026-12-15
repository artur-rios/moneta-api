using ArturRios.Moneta.Command.Input;
using ArturRios.Moneta.Domain;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Shared.Messages;
using FluentValidation;

namespace ArturRios.Moneta.Command.Validation;

/// <summary>UC-40 AF-02: each invalid field is named, as UC-39's details are.</summary>
public class CreateAppCustomerCommandValidator : AbstractValidator<CreateAppCustomerCommand>
{
    public CreateAppCustomerCommandValidator()
    {
        RuleFor(command => command.Email)
            .Must(email => !string.IsNullOrWhiteSpace(email) && email.Trim().Length <= Customer.EmailMaxLength &&
                           InviteSellerCommandValidator.IsAddress(email.Trim()))
            .WithMessage(AppCustomerMessages.EmailInvalid);
        RuleFor(command => command.Name)
            .Must(name => !string.IsNullOrWhiteSpace(name) && name.Trim().Length <= Customer.NameMaxLength)
            .WithMessage(AppCustomerMessages.NameInvalid);
        RuleFor(command => command.BillingCountry)
            .Must(country => Countries.IsKnown(country?.Trim().ToUpperInvariant()))
            .WithMessage(AppCustomerMessages.CountryInvalid);
        RuleFor(command => command.TaxNumber!).Cascade(CascadeMode.Stop)
            .Must(number => number.Trim().Length <= TaxNumbers.MaxLength)
            .WithMessage(AppCustomerMessages.TaxNumberInvalid)
            .Must(TaxNumbers.IsValidBrazilian).WithMessage(AppCustomerMessages.TaxNumberInvalid)
            .When(command => command.BillingCountry?.Trim().ToUpperInvariant() == "BR",
                ApplyConditionTo.CurrentValidator)
            .When(command => !string.IsNullOrWhiteSpace(command.TaxNumber));
        RuleFor(command => command.Reference)
            .Must(reference => reference!.Length <= Customer.ReferenceMaxLength)
            .When(command => command.Reference is not null)
            .WithMessage(AppCustomerMessages.ReferenceInvalid);
    }
}
