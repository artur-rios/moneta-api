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
///     The App API's subscription read (§5.9): the app reads a subscription of its seller, with whether it gives access
///     (FR-EV-13); another seller's is answered as if it did not exist (FR-AU-07).
/// </summary>
public class GetAppSubscriptionQueryHandler(
    AppAccess access,
    IAsyncReadOnlyRepository<Subscription, long> subscriptions)
    : IQueryHandlerAsync<GetAppSubscriptionQuery, AppSubscriptionQueryOutput>
{
    public async Task<DataOutput<AppSubscriptionQueryOutput?>> HandleAsync(GetAppSubscriptionQuery query,
        CancellationToken cancellationToken = default)
    {
        var output = DataOutput<AppSubscriptionQueryOutput?>.New;
        var allowed = await access.CheckAsync(query.IntegrationId, cancellationToken);

        if (!allowed.Allowed)
        {
            return output.WithErrors(allowed.Errors);
        }

        var sellerId = allowed.Integration!.Seller.PublicId;
        var subscription = await subscriptions.Query().AsNoTracking()
            .Include(x => x.Customer)
            .Include(x => x.Price)
            .Include(x => x.ScheduledPrice)
            .Include(x => x.Coupon)
            .FirstOrDefaultAsync(x => x.PublicId == query.SubscriptionId && x.Customer.Seller.PublicId == sellerId,
                cancellationToken);

        return subscription is null
            ? output.WithError(AppSubscriptionMessages.NotFound)
            : output.WithData(new AppSubscriptionQueryOutput { Subscription = AppSubscriptionView.From(subscription) })
                .WithMessage(AppSubscriptionMessages.Retrieved);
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
