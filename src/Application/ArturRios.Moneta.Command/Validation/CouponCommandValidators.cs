using System.Text.RegularExpressions;
using ArturRios.Moneta.Command.Input;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Shared.Messages;
using FluentValidation;

namespace ArturRios.Moneta.Command.Validation;

/// <summary>A coupon's terms as a request gives them.</summary>
public static partial class CouponRules
{
    /// <summary>The currencies Moneta charges in (BR-16).</summary>
    public static readonly string[] Currencies = ["BRL", "USD"];

    public static CouponDuration? ParseDuration(string? duration) =>
        Enum.GetNames<CouponDuration>().FirstOrDefault(name =>
            string.Equals(name, duration?.Trim(), StringComparison.OrdinalIgnoreCase)) is { } found
            ? Enum.Parse<CouponDuration>(found)
            : null;

    public static string? Currency(string? currency) =>
        Currencies.FirstOrDefault(known => string.Equals(known, currency?.Trim(), StringComparison.OrdinalIgnoreCase));

    public static bool ValidCode(string code) => CodePattern().IsMatch(code.Trim());

    public static CouponTerms Terms(CreateCouponCommand command) => new(command.Code!, command.PercentOff,
        command.AmountOff, Currency(command.Currency), ParseDuration(command.Duration)!.Value, command.DurationPeriods,
        command.ExpiresAt, command.MaxUses);

    [GeneratedRegex("^[A-Za-z0-9_-]{1,50}$")]
    private static partial Regex CodePattern();
}

/// <summary>UC-18 AF-03 to AF-05.</summary>
public class CreateCouponCommandValidator : AbstractValidator<CreateCouponCommand>
{
    public CreateCouponCommandValidator(TimeProvider clock)
    {
        RuleFor(command => command.Code).Cascade(CascadeMode.Stop)
            .Must(code => !string.IsNullOrWhiteSpace(code)).WithMessage(CouponMessages.CodeRequired)
            .Must(code => CouponRules.ValidCode(code!)).WithMessage(CouponMessages.CodeInvalid);

        RuleFor(command => command)
            .Must(command => command.PercentOff is null != command.AmountOff is null)
            .WithMessage(CouponMessages.DiscountRequired);

        When(command => command.PercentOff is not null && command.AmountOff is null, () =>
        {
            RuleFor(command => command.PercentOff!.Value)
                .Must(percent => percent is > 0 and <= 100 && decimal.Round(percent, 2) == percent)
                .WithMessage(CouponMessages.PercentInvalid);
            RuleFor(command => command.Currency)
                .Null().WithMessage(CouponMessages.CurrencyWithoutAmount);
        });

        When(command => command.AmountOff is not null && command.PercentOff is null, () =>
        {
            RuleFor(command => command.AmountOff!.Value)
                .GreaterThan(0).WithMessage(CouponMessages.AmountInvalid);
            RuleFor(command => command.Currency)
                .Must(currency => CouponRules.Currency(currency) is not null)
                .WithMessage(CouponMessages.CurrencyInvalid);
        });

        RuleFor(command => command.Duration)
            .Must(duration => CouponRules.ParseDuration(duration) is not null)
            .WithMessage(CouponMessages.DurationInvalid);

        When(command => CouponRules.ParseDuration(command.Duration) == CouponDuration.Repeating, () =>
            RuleFor(command => command.DurationPeriods)
                .Must(periods => periods is >= 1).WithMessage(CouponMessages.PeriodsInvalid));

        When(command => CouponRules.ParseDuration(command.Duration) is CouponDuration.Once or CouponDuration.Forever,
            () => RuleFor(command => command.DurationPeriods)
                .Null().WithMessage(CouponMessages.PeriodsWithoutRepeating));

        RuleFor(command => command.ExpiresAt)
            .Must(expires => expires > clock.GetUtcNow()).WithMessage(CouponMessages.ExpiryPast)
            .When(command => command.ExpiresAt is not null);

        RuleFor(command => command.MaxUses)
            .Must(uses => uses >= 1).WithMessage(CouponMessages.MaxUsesInvalid)
            .When(command => command.MaxUses is not null);
    }
}
