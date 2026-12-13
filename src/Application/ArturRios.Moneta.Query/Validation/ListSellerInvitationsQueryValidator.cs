using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Query.Input;
using ArturRios.Moneta.Shared.Messages;
using FluentValidation;

namespace ArturRios.Moneta.Query.Validation;

public class ListSellerInvitationsQueryValidator : PaginatedQueryValidator<ListSellerInvitationsQuery>
{
    public ListSellerInvitationsQueryValidator() =>
        RuleFor(query => query.State)
            .Must(state => state is null || TryParse(state, out _))
            .WithMessage(SellerInvitationMessages.InvalidState);

    public static bool TryParse(string state, out InvitationState parsed) =>
        Enum.TryParse(state, ignoreCase: true, out parsed) && Enum.IsDefined(parsed) && !int.TryParse(state, out _);
}
