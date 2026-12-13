using ArturRios.Moneta.Command.Input;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Shared.Messages;
using FluentValidation;

namespace ArturRios.Moneta.Command.Validation;

/// <summary>A price's terms as a request gives them, and their fit to the product's kind (FR-CT-06).</summary>
public static class PriceTermsRules
{
    public static PriceInterval? ParseInterval(string? interval) =>
        Enum.GetNames<PriceInterval>().FirstOrDefault(name =>
            string.Equals(name, interval?.Trim(), StringComparison.OrdinalIgnoreCase)) is { } found
            ? Enum.Parse<PriceInterval>(found)
            : null;

    public static PriceTerms Terms(PriceTermsCommand command) => new(command.AmountBrl, command.AmountUsd,
        ParseInterval(command.Interval), command.TrialDays, command.PerSeat ?? false);

    /// <summary>UC-17 AF-03: why <paramref name="terms" /> don't fit a product of <paramref name="kind" />, if they don't.</summary>
    public static string? KindProblem(ProductKind kind, PriceTerms terms) => kind switch
    {
        ProductKind.Plan when terms.Interval is null => PriceMessages.PlanNeedsInterval,
        ProductKind.OneOff when terms.Interval is not null || terms.TrialDays is not null || terms.PerSeat =>
            PriceMessages.OneOffHasPlanTerms,
        _ => null
    };
}

/// <summary>UC-17 AF-02 and AF-04, and an interval that is neither Monthly nor Yearly.</summary>
public abstract class PriceTermsValidator<T> : AbstractValidator<T> where T : PriceTermsCommand
{
    protected PriceTermsValidator()
    {
        RuleFor(command => command)
            .Must(command => command.AmountBrl is not null || command.AmountUsd is not null)
            .WithMessage(PriceMessages.AmountRequired)
            .Must(command => command.AmountBrl is null or > 0 && command.AmountUsd is null or > 0)
            .WithMessage(PriceMessages.AmountNotPositive);
        RuleFor(command => command.Interval)
            .Must(interval => PriceTermsRules.ParseInterval(interval) is not null)
            .WithMessage(PriceMessages.IntervalInvalid)
            .When(command => command.Interval is not null);
        RuleFor(command => command.TrialDays)
            .InclusiveBetween(Price.MinTrialDays, Price.MaxTrialDays)
            .WithMessage(PriceMessages.TrialOutOfRange)
            .When(command => command.TrialDays is not null);
    }
}

public class CreatePriceCommandValidator : PriceTermsValidator<CreatePriceCommand>;

public class UpdatePriceCommandValidator : PriceTermsValidator<UpdatePriceCommand>;
