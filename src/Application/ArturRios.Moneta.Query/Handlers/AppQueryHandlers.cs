using ArturRios.Data.Relational.Core.Interfaces;
using ArturRios.Mediator.Query.Interfaces;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Query.Input;
using ArturRios.Moneta.Query.Output;
using ArturRios.Moneta.Shared.Apps;
using ArturRios.Moneta.Shared.Checkouts;
using ArturRios.Moneta.Shared.Messages;
using ArturRios.Output;
using Microsoft.EntityFrameworkCore;

namespace ArturRios.Moneta.Query.Handlers;

/// <summary>
///     UC-19 step 1 (FR-CT-10): an app reads its seller's products that are not archived, oldest first, each with its
///     prices that are not archived (FR-CT-09).
/// </summary>
public class ListAppProductsQueryHandler(
    AppAccess access,
    IAsyncReadOnlyRepository<Product, long> products,
    IAsyncReadOnlyRepository<Price, long> prices)
    : IQueryHandlerAsync<ListAppProductsQuery, AppProductsQueryOutput>
{
    public async Task<DataOutput<AppProductsQueryOutput?>> HandleAsync(ListAppProductsQuery query,
        CancellationToken cancellationToken = default)
    {
        var output = DataOutput<AppProductsQueryOutput?>.New;
        var allowed = await access.CheckAsync(query.IntegrationId, cancellationToken);

        if (!allowed.Allowed)
        {
            return output.WithErrors(allowed.Errors);
        }

        var sellerId = allowed.Integration!.Seller.PublicId;

        var found = await products.Query().AsNoTracking()
            .Where(x => x.Seller.PublicId == sellerId && x.ArchivedAt == null)
            .OrderBy(x => x.Id)
            .ToListAsync(cancellationToken);

        var priced = (await prices.Query().AsNoTracking().Include(x => x.Product)
                .Where(x => x.Product.Seller.PublicId == sellerId && x.Product.ArchivedAt == null &&
                            x.ArchivedAt == null)
                .OrderBy(x => x.Id)
                .ToListAsync(cancellationToken))
            .ToLookup(x => x.Product.PublicId);

        return output.WithData(new AppProductsQueryOutput
        {
            Products = [.. found.Select(product => AppProductView.From(product, priced[product.PublicId]))]
        })
            .WithMessage(CheckoutMessages.ProductsRetrieved);
    }
}

/// <summary>
///     UC-20 step 1 (FR-CK-06, FR-AU-13): anyone holding a checkout's address reads its page; an Open or Failed checkout
///     past its expiry reads as Expired (AF-02).
/// </summary>
public class GetCheckoutPageQueryHandler(CheckoutPages pages)
    : IQueryHandlerAsync<GetCheckoutPageQuery, CheckoutPageQueryOutput>
{
    public async Task<DataOutput<CheckoutPageQueryOutput?>> HandleAsync(GetCheckoutPageQuery query,
        CancellationToken cancellationToken = default)
    {
        var output = DataOutput<CheckoutPageQueryOutput?>.New;
        var checkout = await pages.FindAsync(query.CheckoutId, cancellationToken);

        return checkout is null
            ? output.WithError(CheckoutPageMessages.NotFound)
            : output.WithData(new CheckoutPageQueryOutput { Checkout = await pages.ViewAsync(checkout, cancellationToken) })
                .WithMessage(CheckoutPageMessages.Retrieved);
    }
}
