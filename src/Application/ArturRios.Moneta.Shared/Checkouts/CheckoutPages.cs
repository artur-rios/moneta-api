using ArturRios.Data.Relational.Core.Interfaces;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace ArturRios.Moneta.Shared.Checkouts;

/// <summary>Reads a checkout for its page, with what the page shows, and the accounts its currency is paid at.</summary>
public sealed class CheckoutPages(
    IAsyncReadOnlyRepository<Checkout, long> checkouts,
    IAsyncReadOnlyRepository<PaymentOrderEntry, long> orders,
    TimeProvider clock)
{
    public DateTimeOffset Now => clock.GetUtcNow();

    /// <summary>The checkout with its seller, price, product, coupon, customer, account, subscription and bill.</summary>
    public Task<Checkout?> FindAsync(Guid checkoutId, CancellationToken cancellationToken) => checkouts.Query()
        .Include(x => x.Seller)
        .Include(x => x.Integration)
        .Include(x => x.Price).ThenInclude(x => x.Product)
        .Include(x => x.Coupon).ThenInclude(x => x!.Products)
        .Include(x => x.Customer)
        .Include(x => x.PaymentAccount)
        .Include(x => x.Subscription)
        .Include(x => x.Bill).ThenInclude(x => x!.Lines)
        .FirstOrDefaultAsync(x => x.PublicId == checkoutId, cancellationToken);

    /// <summary>FR-CK-09: the methods some active account of the seller takes in the checkout's currency.</summary>
    public async Task<IReadOnlyList<PaymentMethodKind>> MethodsAsync(Checkout checkout,
        CancellationToken cancellationToken)
    {
        if (checkout.Currency is not { } currency)
        {
            return [];
        }

        var sellerId = checkout.Seller.Id;
        var methods = await orders.Query()
            .Where(x => x.SellerId == sellerId && x.Currency == currency &&
                        x.PaymentAccount.State == PaymentAccountState.Active)
            .Select(x => x.Method)
            .Distinct()
            .ToListAsync(cancellationToken);

        return [.. methods.Order()];
    }

    /// <summary>FR-CK-10: the first active account in the seller's card order for the checkout's currency.</summary>
    public Task<PaymentAccount?> CardAccountAsync(Checkout checkout, CancellationToken cancellationToken)
    {
        var sellerId = checkout.Seller.Id;
        var currency = checkout.Currency;

        return orders.Query()
            .Where(x => x.SellerId == sellerId && x.Currency == currency && x.Method == PaymentMethodKind.Card &&
                        x.PaymentAccount.State == PaymentAccountState.Active)
            .OrderBy(x => x.Position)
            .Select(x => x.PaymentAccount)
            .FirstOrDefaultAsync(cancellationToken);
    }

    public async Task<CheckoutPageView> ViewAsync(Checkout checkout, CancellationToken cancellationToken) =>
        CheckoutPageView.From(checkout, await MethodsAsync(checkout, cancellationToken), Now);
}
