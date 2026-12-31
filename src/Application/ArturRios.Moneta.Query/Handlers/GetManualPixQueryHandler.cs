using ArturRios.Data.Relational.Core.Interfaces;
using ArturRios.Mediator.Query.Interfaces;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Query.Input;
using ArturRios.Moneta.Query.Output;
using ArturRios.Moneta.Shared.Messages;
using ArturRios.Moneta.Shared.Sellers;
using ArturRios.Output;
using Microsoft.EntityFrameworkCore;

namespace ArturRios.Moneta.Query.Handlers;

/// <summary>
///     UC-11 step 1: any member reads the seller's manual Pix, a suspended seller's too; only its Owners change it.
///     A Pix key is no secret: the checkout shows it to whoever pays.
/// </summary>
public class GetManualPixQueryHandler(SellerAccess access, IAsyncReadOnlyRepository<ManualPix, long> manualPixes)
    : IQueryHandlerAsync<GetManualPixQuery, ManualPixQueryOutput>
{
    public async Task<DataOutput<ManualPixQueryOutput?>> HandleAsync(GetManualPixQuery query,
        CancellationToken cancellationToken = default)
    {
        var output = DataOutput<ManualPixQueryOutput?>.New;

        var allowed = await access.CheckAsync(query.SellerId, query.IdentityId, SellerPermission.Read,
            cancellationToken);

        if (!allowed.Allowed)
        {
            return output.WithErrors(allowed.Errors);
        }

        var manualPix = await manualPixes.Query()
            .FirstOrDefaultAsync(x => x.Seller.PublicId == query.SellerId, cancellationToken);

        return output.WithData(ManualPixQueryOutput.From(manualPix)).WithMessage(ManualPixMessages.Retrieved);
    }
}
