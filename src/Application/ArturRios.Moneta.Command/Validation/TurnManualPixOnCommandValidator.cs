using ArturRios.Moneta.Command.Input;
using ArturRios.Moneta.Domain;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Shared.Messages;
using FluentValidation;

namespace ArturRios.Moneta.Command.Validation;

/// <summary>UC-11 step 3, AF-02: each missing or invalid field is named.</summary>
public class TurnManualPixOnCommandValidator : AbstractValidator<TurnManualPixOnCommand>
{
    public TurnManualPixOnCommandValidator()
    {
        RuleFor(command => command.PixKey)
            .Cascade(CascadeMode.Stop)
            .Must(key => !string.IsNullOrWhiteSpace(key)).WithMessage(ManualPixMessages.PixKeyRequired)
            .Must(PixKeys.IsValid).WithMessage(ManualPixMessages.PixKeyInvalid);

        RuleFor(command => command.ReceiverName)
            .Cascade(CascadeMode.Stop)
            .Must(name => !string.IsNullOrWhiteSpace(name)).WithMessage(ManualPixMessages.ReceiverNameRequired)
            .Must(name => name!.Trim().Length <= ManualPix.ReceiverNameMaxLength)
            .WithMessage(ManualPixMessages.ReceiverNameTooLong);

        RuleFor(command => command.ReceiverCity)
            .Cascade(CascadeMode.Stop)
            .Must(city => !string.IsNullOrWhiteSpace(city)).WithMessage(ManualPixMessages.ReceiverCityRequired)
            .Must(city => city!.Trim().Length <= ManualPix.ReceiverCityMaxLength)
            .WithMessage(ManualPixMessages.ReceiverCityTooLong);
    }
}
