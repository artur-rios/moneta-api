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

/// <summary>UC-16 step 1: any member reads the seller's products, archived ones included, oldest first.</summary>
public class ListProductsQueryHandler(SellerAccess access, IAsyncReadOnlyRepository<Product, long> products)
    : IQueryHandlerAsync<ListProductsQuery, ProductsQueryOutput>
{
    public async Task<DataOutput<ProductsQueryOutput?>> HandleAsync(ListProductsQuery query,
        CancellationToken cancellationToken = default)
    {
        var output = DataOutput<ProductsQueryOutput?>.New;

        var allowed = await access.CheckAsync(query.SellerId, query.IdentityId, SellerPermission.Read,
            cancellationToken);

        if (!allowed.Allowed)
        {
            return output.WithErrors(allowed.Errors);
        }

        var found = await products.Query()
            .Where(x => x.Seller.PublicId == query.SellerId)
            .OrderBy(x => x.Id)
            .ToListAsync(cancellationToken);

        return output.WithData(new ProductsQueryOutput { Products = [.. found.Select(ProductView.From)] })
            .WithMessage(ProductMessages.Retrieved);
    }
}
