using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Query.Input;
using ArturRios.Moneta.Shared.Messages;
using FluentValidation;

namespace ArturRios.Moneta.Query.Validation;

public class ListPlatformSellersQueryValidator : PaginatedQueryValidator<ListPlatformSellersQuery>
{
    public ListPlatformSellersQueryValidator() =>
        RuleFor(query => query.State)
            .Must(state => state is null || TryParse(state, out _))
            .WithMessage(PlatformSellerMessages.InvalidState);

    public static bool TryParse(string state, out SellerState parsed) =>
        Enum.TryParse(state, ignoreCase: true, out parsed) && Enum.IsDefined(parsed) && !int.TryParse(state, out _);
}
