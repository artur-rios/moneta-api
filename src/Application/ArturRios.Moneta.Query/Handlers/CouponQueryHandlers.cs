using ArturRios.Data.Relational.Core.Interfaces;
using ArturRios.Mediator.Query.Interfaces;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Query.Input;
using ArturRios.Moneta.Query.Output;
using ArturRios.Moneta.Shared.Catalogue;
using ArturRios.Moneta.Shared.Messages;
using ArturRios.Moneta.Shared.Sellers;
using ArturRios.Output;
using Microsoft.EntityFrameworkCore;

namespace ArturRios.Moneta.Query.Handlers;

/// <summary>UC-18 step 1: any member reads the seller's coupons, archived ones included, oldest first.</summary>
public class ListCouponsQueryHandler(SellerAccess access, IAsyncReadOnlyRepository<Coupon, long> coupons)
    : IQueryHandlerAsync<ListCouponsQuery, CouponsQueryOutput>
{
    public async Task<DataOutput<CouponsQueryOutput?>> HandleAsync(ListCouponsQuery query,
        CancellationToken cancellationToken = default)
    {
        var output = DataOutput<CouponsQueryOutput?>.New;

        var allowed = await access.CheckAsync(query.SellerId, query.IdentityId, SellerPermission.Read,
            cancellationToken);

        if (!allowed.Allowed)
        {
            return output.WithErrors(allowed.Errors);
        }

        var found = await coupons.Query().Include(x => x.Products)
            .Where(x => x.Seller.PublicId == query.SellerId)
            .OrderBy(x => x.Id)
            .ToListAsync(cancellationToken);

        return output.WithData(new CouponsQueryOutput { Coupons = [.. found.Select(CouponView.From)] })
            .WithMessage(CouponMessages.Retrieved);
    }
}
