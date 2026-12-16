using ArturRios.Moneta.Command.Input;
using ArturRios.Moneta.Domain;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Shared.Messages;
using FluentValidation;

namespace ArturRios.Moneta.Command.Validation;

/// <summary>UC-37 step 2: a return address, when given, is an absolute <c>https</c> one, as a checkout's are.</summary>
public class CreateSessionLinkCommandValidator : AbstractValidator<CreateSessionLinkCommand>
{
    public CreateSessionLinkCommandValidator() =>
        RuleFor(command => command.ReturnUrl).Must(Checkout.IsValidReturnUrl)
            .When(command => command.ReturnUrl is not null)
            .WithMessage(CustomerAreaMessages.ReturnUrlInvalid);
}

/// <summary>UC-38 AF-03: a bare address, as invitations take.</summary>
public class RequestSessionLinkCommandValidator : AbstractValidator<RequestSessionLinkCommand>
{
    public RequestSessionLinkCommandValidator() =>
        RuleFor(command => command.Email)
            .Must(email => !string.IsNullOrWhiteSpace(email) && InviteSellerCommandValidator.IsAddress(email))
            .WithMessage(CustomerAreaMessages.EmailInvalid);
}

/// <summary>UC-39 AF-02: each invalid field is named. Whether a CPF or CNPJ is required is the seller's (handler).</summary>
public class UpdateCustomerDetailsCommandValidator : AbstractValidator<UpdateCustomerDetailsCommand>
{
    public UpdateCustomerDetailsCommandValidator()
    {
        RuleFor(command => command.Name)
            .Must(name => !string.IsNullOrWhiteSpace(name) && name.Trim().Length <= Customer.NameMaxLength)
            .WithMessage(CustomerAreaMessages.NameInvalid);
        RuleFor(command => command.BillingCountry)
            .Must(country => Countries.IsKnown(country?.Trim().ToUpperInvariant()))
            .WithMessage(CustomerAreaMessages.CountryInvalid);
        RuleFor(command => command.TaxNumber!).Cascade(CascadeMode.Stop)
            .Must(number => number.Trim().Length <= TaxNumbers.MaxLength)
            .WithMessage(CustomerAreaMessages.TaxNumberInvalid)
            .Must(TaxNumbers.IsValidBrazilian).WithMessage(CustomerAreaMessages.TaxNumberInvalid)
            .When(command => command.BillingCountry?.Trim().ToUpperInvariant() == "BR",
                ApplyConditionTo.CurrentValidator)
            .When(command => !string.IsNullOrWhiteSpace(command.TaxNumber));
    }
}
