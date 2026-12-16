using ArturRios.Moneta.Command.Input;
using ArturRios.Moneta.Domain;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Shared.Messages;
using FluentValidation;

namespace ArturRios.Moneta.Command.Validation;

/// <summary>UC-20 AF-04: the fields the customer typed. Whether a CPF or CNPJ is required is the seller's (handler).</summary>
public class SetCheckoutCustomerCommandValidator : AbstractValidator<SetCheckoutCustomerCommand>
{
    public SetCheckoutCustomerCommandValidator()
    {
        RuleFor(command => command.Email).Cascade(CascadeMode.Stop)
            .NotEmpty().WithMessage(CheckoutMessages.EmailInvalid)
            .MaximumLength(Customer.EmailMaxLength).WithMessage(CheckoutMessages.EmailInvalid)
            .EmailAddress().WithMessage(CheckoutMessages.EmailInvalid);
        RuleFor(command => command.Name).Cascade(CascadeMode.Stop)
            .Must(name => !string.IsNullOrWhiteSpace(name)).WithMessage(CheckoutPageMessages.NameInvalid)
            .Must(name => name!.Trim().Length <= Customer.NameMaxLength).WithMessage(CheckoutPageMessages.NameInvalid);
        RuleFor(command => command.BillingCountry)
            .Must(country => Countries.IsKnown(country?.Trim().ToUpperInvariant()))
            .WithMessage(CheckoutPageMessages.CountryInvalid);
        RuleFor(command => command.TaxNumber!).Cascade(CascadeMode.Stop)
            .MaximumLength(TaxNumbers.MaxLength).WithMessage(CheckoutPageMessages.TaxNumberInvalid)
            .Must(TaxNumbers.IsValidBrazilian).WithMessage(CheckoutPageMessages.TaxNumberInvalid)
            .When(command => !string.IsNullOrWhiteSpace(command.TaxNumber) &&
                             command.BillingCountry?.Trim().ToUpperInvariant() == "BR");
    }
}
