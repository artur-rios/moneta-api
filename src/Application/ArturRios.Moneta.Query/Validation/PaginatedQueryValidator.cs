using ArturRios.Mediator.Query;
using ArturRios.Moneta.Shared.Messages;
using FluentValidation;

namespace ArturRios.Moneta.Query.Validation;

/// <summary>The page bounds every paged list checks, as heimdall-api's lists do.</summary>
public abstract class PaginatedQueryValidator<TQuery> : AbstractValidator<TQuery> where TQuery : BaseQuery
{
    public const int MaxPageSize = 100;

    public const int MaxPageNumber = int.MaxValue / MaxPageSize;

    protected PaginatedQueryValidator()
    {
        RuleFor(query => query.PageNumber).InclusiveBetween(1, MaxPageNumber)
            .WithMessage(PaginationMessages.InvalidPageNumber);
        RuleFor(query => query.PageSize).InclusiveBetween(1, MaxPageSize)
            .WithMessage(PaginationMessages.InvalidPageSize);
    }
}
