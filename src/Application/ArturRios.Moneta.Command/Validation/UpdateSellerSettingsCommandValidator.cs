using ArturRios.Moneta.Command.Input;
using ArturRios.Moneta.Domain;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Shared.Messages;
using FluentValidation;

namespace ArturRios.Moneta.Command.Validation;

public class UpdateSellerSettingsCommandValidator : AbstractValidator<UpdateSellerSettingsCommand>
{
    public const int MinSuspensionDays = 1;
    public const int MaxSuspensionDays = 90;
    public const int MinRetentionYears = 5;
    public const int MaxRetentionYears = 100;

    public UpdateSellerSettingsCommandValidator()
    {
        RuleFor(command => command.Name)
            .Cascade(CascadeMode.Stop)
            .Must(name => !string.IsNullOrWhiteSpace(name)).WithMessage(SellerSettingsMessages.NameRequired)
            .Must(name => name!.Trim().Length <= Seller.NameMaxLength).WithMessage(SellerSettingsMessages.NameTooLong);

        RuleFor(command => command.Country)
            .Cascade(CascadeMode.Stop)
            .Must(country => !string.IsNullOrWhiteSpace(country)).WithMessage(SellerSettingsMessages.CountryRequired)
            .Must(country => Countries.IsKnown(country!.Trim().ToUpperInvariant()))
            .WithMessage(SellerSettingsMessages.CountryUnknown);

        // AF-02: checked against the country sent, whatever it was.
        RuleFor(command => command.TaxNumber)
            .Must(number => TaxNumbers.IsValidBrazilian(number!)).WithMessage(SellerSettingsMessages.TaxNumberInvalid)
            .When(command => IsBrazil(command.Country) && !string.IsNullOrWhiteSpace(command.TaxNumber));

        RuleFor(command => command.TaxNumber)
            .Must(number => number!.Trim().Length <= TaxNumbers.MaxLength)
            .WithMessage(SellerSettingsMessages.TaxNumberTooLong)
            .When(command => !IsBrazil(command.Country) && !string.IsNullOrWhiteSpace(command.TaxNumber));

        // AF-04.
        RuleFor(command => command.SuspensionDays)
            .Cascade(CascadeMode.Stop)
            .NotNull().WithMessage(SellerSettingsMessages.SuspensionDaysRequired)
            .InclusiveBetween(MinSuspensionDays, MaxSuspensionDays)
            .WithMessage(SellerSettingsMessages.SuspensionDaysOutOfRange);

        RuleFor(command => command.RetentionYears)
            .Cascade(CascadeMode.Stop)
            .NotNull().WithMessage(SellerSettingsMessages.RetentionYearsRequired)
            .GreaterThanOrEqualTo(MinRetentionYears).WithMessage(SellerSettingsMessages.RetentionYearsTooShort)
            .LessThanOrEqualTo(MaxRetentionYears).WithMessage(SellerSettingsMessages.RetentionYearsTooLong);

        RuleFor(command => command.CustomerCouponCodes)
            .NotNull().WithMessage(SellerSettingsMessages.CustomerCouponCodesRequired);
    }

    private static bool IsBrazil(string? country) =>
        string.Equals(country?.Trim(), "BR", StringComparison.OrdinalIgnoreCase);
}
