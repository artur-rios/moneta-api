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

/// <summary>
///     UC-16 step 1: any member reads the seller's products with their prices (UC-17), archived ones included, oldest
///     first.
/// </summary>
public class ListProductsQueryHandler(
    SellerAccess access,
    IAsyncReadOnlyRepository<Product, long> products,
    IAsyncReadOnlyRepository<Price, long> prices)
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

        var priced = (await prices.Query().Include(x => x.Product)
                .Where(x => x.Product.Seller.PublicId == query.SellerId)
                .OrderBy(x => x.Id)
                .ToListAsync(cancellationToken))
            .ToLookup(x => x.Product.PublicId);

        return output.WithData(new ProductsQueryOutput
        {
            Products = [.. found.Select(product => ProductView.From(product, priced[product.PublicId]))]
        })
            .WithMessage(ProductMessages.Retrieved);
    }
}
