using ArturRios.Moneta.Command.Input;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Shared.Messages;
using FluentValidation;

namespace ArturRios.Moneta.Command.Validation;

/// <summary>UC-13 AF-02, but the name's uniqueness, which the handler checks.</summary>
public class CreateIntegrationCommandValidator : AbstractValidator<CreateIntegrationCommand>
{
    public CreateIntegrationCommandValidator() =>
        RuleFor(command => command.Name).Cascade(CascadeMode.Stop)
            .Must(name => !string.IsNullOrWhiteSpace(name)).WithMessage(IntegrationMessages.NameRequired)
            .Must(name => name!.Trim().Length <= Integration.NameMaxLength).WithMessage(IntegrationMessages.NameTooLong);
}

/// <summary>UC-14 AF-02 (FR-EV-01).</summary>
public class SetWebhookEndpointCommandValidator : AbstractValidator<SetWebhookEndpointCommand>
{
    public SetWebhookEndpointCommandValidator() =>
        RuleFor(command => command.Url).Must(WebhookEndpoint.IsValidUrl)
            .WithMessage(WebhookEndpointMessages.UrlInvalid);
}
