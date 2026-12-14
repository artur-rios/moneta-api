using ArturRios.Moneta.Command.Input;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Shared.Messages;
using FluentValidation;

namespace ArturRios.Moneta.Command.Validation;

/// <summary>UC-19 AF-05 (the quantity's floor), AF-08 and AF-11; the catalogue is the handler's.</summary>
public class OpenCheckoutCommandValidator : AbstractValidator<OpenCheckoutCommand>
{
    public OpenCheckoutCommandValidator(TimeProvider clock)
    {
        RuleFor(command => command.PriceId).NotNull().WithMessage(CheckoutMessages.PriceRequired);
        RuleFor(command => command.Quantity).Must(quantity => quantity is null or >= 1)
            .WithMessage(CheckoutMessages.QuantityTooLow);
        RuleFor(command => command).Must(command => command.CustomerId is null || command.Email is null)
            .WithMessage(CheckoutMessages.CustomerOrEmail);
        RuleFor(command => command.Email!).Cascade(CascadeMode.Stop)
            .MaximumLength(Customer.EmailMaxLength).WithMessage(CheckoutMessages.EmailInvalid)
            .EmailAddress().WithMessage(CheckoutMessages.EmailInvalid)
            .When(command => command.Email is not null);
        RuleFor(command => command.Reference).Must(reference => reference is null ||
                                                               reference.Length <= Customer.ReferenceMaxLength)
            .WithMessage(CheckoutMessages.ReferenceTooLong);
        RuleFor(command => command.ExpiresAt).Cascade(CascadeMode.Stop)
            .Must(expiry => expiry is null || expiry > clock.GetUtcNow()).WithMessage(CheckoutMessages.ExpiryPassed)
            .Must(expiry => expiry is null || expiry <= clock.GetUtcNow() + Checkout.MaxLifetime)
            .WithMessage(CheckoutMessages.ExpiryTooFar);
        RuleFor(command => command.SuccessUrl).Must(Checkout.IsValidReturnUrl)
            .WithMessage(CheckoutMessages.SuccessUrlInvalid);
        RuleFor(command => command.CancelUrl).Must(Checkout.IsValidReturnUrl)
            .WithMessage(CheckoutMessages.CancelUrlInvalid);
        RuleFor(command => command.Metadata).Cascade(CascadeMode.Stop)
            .Must(metadata => metadata is null || metadata.Count <= Checkout.MetadataMaxEntries)
            .WithMessage(CheckoutMessages.MetadataTooMany)
            .Must(metadata => metadata is null || metadata.Keys.All(key =>
                key.Length is >= 1 and <= Checkout.MetadataKeyMaxLength))
            .WithMessage(CheckoutMessages.MetadataKeyInvalid)
            .Must(metadata => metadata is null || metadata.Values.All(value =>
                value is not null && value.Length <= Checkout.MetadataValueMaxLength))
            .WithMessage(CheckoutMessages.MetadataValueTooLong);
    }
}
