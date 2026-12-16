using ArturRios.Data.Relational.Core.Interfaces;
using ArturRios.Mediator.Query.Interfaces;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Query.Input;
using ArturRios.Moneta.Query.Output;
using ArturRios.Moneta.Shared.Messages;
using ArturRios.Output;
using Microsoft.EntityFrameworkCore;

namespace ArturRios.Moneta.Query.Handlers;

/// <summary>
///     FR-AU-04: the sellers the signed-in person is a member of, by name, with their role in each, and no other (UC-02
///     step 7, AF-07).
/// </summary>
public class ListMySellersQueryHandler(IAsyncReadOnlyRepository<Member, long> members)
    : IQueryHandlerAsync<ListMySellersQuery, SellerMembershipsQueryOutput>
{
    public async Task<DataOutput<SellerMembershipsQueryOutput?>> HandleAsync(ListMySellersQuery query,
        CancellationToken cancellationToken = default)
    {
        var sellers = await members.Query()
            .Where(x => x.HeimdallIdentityId == query.IdentityId)
            .OrderBy(x => x.Seller.Name)
            .ThenBy(x => x.Seller.Id)
            .Select(x => new SellerMembershipQueryOutput
            {
                SellerId = x.Seller.PublicId,
                Name = x.Seller.Name,
                Country = x.Seller.Country,
                State = x.Seller.State,
                Role = x.Role
            })
            .ToListAsync(cancellationToken);

        return DataOutput<SellerMembershipsQueryOutput?>.New
            .WithData(new SellerMembershipsQueryOutput { Sellers = sellers })
            .WithMessage(SellerMessages.MembershipsRetrieved);
    }
}
