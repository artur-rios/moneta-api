using ArturRios.Moneta.Command.Input;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Shared.Messages;
using FluentValidation;

namespace ArturRios.Moneta.Command.Validation;

/// <summary>A product kind as a request names it, in any case; never a number.</summary>
public static class ProductKinds
{
    public static ProductKind? Parse(string? kind) =>
        Enum.GetNames<ProductKind>().FirstOrDefault(name =>
            string.Equals(name, kind?.Trim(), StringComparison.OrdinalIgnoreCase)) is { } found
            ? Enum.Parse<ProductKind>(found)
            : null;
}

/// <summary>UC-16 AF-02.</summary>
public class CreateProductCommandValidator : AbstractValidator<CreateProductCommand>
{
    public CreateProductCommandValidator()
    {
        RuleFor(command => command.Name).Cascade(CascadeMode.Stop)
            .Must(name => !string.IsNullOrWhiteSpace(name)).WithMessage(ProductMessages.NameRequired)
            .Must(name => name!.Trim().Length <= Product.NameMaxLength).WithMessage(ProductMessages.NameTooLong);
        RuleFor(command => command.Description)
            .Must(description => description is null || description.Trim().Length <= Product.DescriptionMaxLength)
            .WithMessage(ProductMessages.DescriptionTooLong);
        RuleFor(command => command.Kind)
            .Must(kind => ProductKinds.Parse(kind) is not null).WithMessage(ProductMessages.KindInvalid);
    }
}

/// <summary>UC-16 step 3, AF-02.</summary>
public class UpdateProductCommandValidator : AbstractValidator<UpdateProductCommand>
{
    public UpdateProductCommandValidator()
    {
        RuleFor(command => command.Name).Cascade(CascadeMode.Stop)
            .Must(name => !string.IsNullOrWhiteSpace(name)).WithMessage(ProductMessages.NameRequired)
            .Must(name => name!.Trim().Length <= Product.NameMaxLength).WithMessage(ProductMessages.NameTooLong);
        RuleFor(command => command.Description)
            .Must(description => description is null || description.Trim().Length <= Product.DescriptionMaxLength)
            .WithMessage(ProductMessages.DescriptionTooLong);
        RuleFor(command => command.Kind)
            .Must(kind => ProductKinds.Parse(kind) is not null).WithMessage(ProductMessages.KindInvalid)
            .When(command => command.Kind is not null);
    }
}
