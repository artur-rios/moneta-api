using ArturRios.Data.Relational.Core.Interfaces;
using ArturRios.Mediator.Query.Interfaces;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Query.Input;
using ArturRios.Moneta.Query.Output;
using ArturRios.Moneta.Query.Validation;
using ArturRios.Moneta.Shared.Messages;
using ArturRios.Output;
using FluentValidation;

namespace ArturRios.Moneta.Query.Handlers;

/// <summary>
///     UC-03 step 1, FR-PL-10: the sellers by name, with their state, creation date and number of members, and nothing
///     inside them.
/// </summary>
public class ListPlatformSellersQueryHandler(
    IAsyncReadOnlyRepository<Seller, long> sellers,
    IValidator<ListPlatformSellersQuery> validator)
    : IPaginatedQueryHandlerAsync<ListPlatformSellersQuery, PlatformSellerQueryOutput>
{
    public async Task<PaginatedOutput<PlatformSellerQueryOutput>> HandleAsync(ListPlatformSellersQuery query,
        CancellationToken cancellationToken = default)
    {
        var validation = await validator.ValidateAsync(query, cancellationToken);

        if (!validation.IsValid)
        {
            return PaginatedOutput<PlatformSellerQueryOutput>.New
                .WithErrors(validation.Errors.Select(failure => failure.ErrorMessage));
        }

        var rows = sellers.Query();

        if (query.State is { } state && ListPlatformSellersQueryValidator.TryParse(state, out var wanted))
        {
            rows = rows.Where(x => x.State == wanted);
        }

        var page = await rows
            .OrderBy(x => x.Name)
            .ThenBy(x => x.Id)
            .Select(x => new PlatformSellerQueryOutput
            {
                Id = x.PublicId,
                Name = x.Name,
                Country = x.Country,
                State = x.State,
                CreatedAt = x.CreatedAt,
                Members = x.Members.Count
            })
            .PaginateAsync(query.PageNumber, query.PageSize, cancellationToken: cancellationToken);

        return page.WithMessage(PlatformSellerMessages.Retrieved);
    }
}
