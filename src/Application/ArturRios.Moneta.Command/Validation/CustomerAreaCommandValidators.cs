using ArturRios.Moneta.Command.Input;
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
