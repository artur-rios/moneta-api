using System.Linq.Expressions;
using ArturRios.Data.Relational.Core.Interfaces;
using ArturRios.Moneta.Domain;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace ArturRios.Moneta.Shared.Checkouts;

/// <summary>
///     Reads a checkout for its page, with what the page shows, the accounts its currency is paid at, and whether it
///     offers manual Pix.
/// </summary>
public sealed class CheckoutPages(
    IAsyncReadOnlyRepository<Checkout, long> checkouts,
    IAsyncReadOnlyRepository<PaymentOrderEntry, long> orders,
    IAsyncReadOnlyRepository<ManualPix, long> manualPixes,
    IAsyncReadOnlyRepository<Customer, long> customers,
    TimeProvider clock)
{
    public DateTimeOffset Now => clock.GetUtcNow();

    /// <summary>The checkout with its seller, price, product, coupon, customer, account, subscription and bill.</summary>
    public Task<Checkout?> FindAsync(Guid checkoutId, CancellationToken cancellationToken) =>
        FindAsync(x => x.PublicId == checkoutId, cancellationToken);

    /// <summary>The first checkout <paramref name="where" /> matches, as <see cref="FindAsync(Guid, CancellationToken)" /> reads it.</summary>
    public Task<Checkout?> FindAsync(Expression<Func<Checkout, bool>> where, CancellationToken cancellationToken) =>
        Read().FirstOrDefaultAsync(where, cancellationToken);

    /// <summary>Up to <paramref name="count" /> checkouts <paramref name="where" /> matches, oldest first.</summary>
    public Task<List<Checkout>> ListAsync(Expression<Func<Checkout, bool>> where, int count,
        CancellationToken cancellationToken) =>
        Read().Where(where).OrderBy(x => x.Id).Take(count).ToListAsync(cancellationToken);

    private IQueryable<Checkout> Read() => checkouts.Query()
        .Include(x => x.Seller)
        .Include(x => x.Integration)
        .Include(x => x.Price).ThenInclude(x => x.Product)
        .Include(x => x.Coupon).ThenInclude(x => x!.Products)
        .Include(x => x.Customer)
        .Include(x => x.PaymentAccount)
        .Include(x => x.Subscription)
        .Include(x => x.Bill).ThenInclude(x => x!.Lines);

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

    /// <summary>FR-CK-10: the active accounts of the seller's card order for the checkout's currency, in order.</summary>
    public Task<List<PaymentAccount>> CardAccountsAsync(Checkout checkout, CancellationToken cancellationToken)
    {
        var sellerId = checkout.Seller.Id;
        var currency = checkout.Currency;

        return orders.Query()
            .Where(x => x.SellerId == sellerId && x.Currency == currency && x.Method == PaymentMethodKind.Card &&
                        x.PaymentAccount.State == PaymentAccountState.Active)
            .OrderBy(x => x.Position)
            .Select(x => x.PaymentAccount)
            .ToListAsync(cancellationToken);
    }

    /// <summary>The checkout's customer, or the seller's customer with its email (FR-CU-01), ignoring case.</summary>
    public async Task<Customer?> CustomerAsync(Checkout checkout, CancellationToken cancellationToken) =>
        checkout.Customer is not null || checkout.Email is null
            ? checkout.Customer
            : await CustomerAsync(checkout.Seller, checkout.Email, cancellationToken);

    /// <summary>The seller's live customer with <paramref name="email" />, ignoring case (FR-CU-01).</summary>
    public Task<Customer?> CustomerAsync(Seller seller, string email, CancellationToken cancellationToken)
    {
        var sellerId = seller.Id;
        var normalized = Customer.Normalize(email);

        return customers.Query()
            .FirstOrDefaultAsync(x => x.SellerId == sellerId && x.NormalizedEmail == normalized && x.DeletedAt == null,
                cancellationToken);
    }

    /// <summary>The seller's manual Pix, on or off; null when it was never turned on (UC-11).</summary>
    public Task<ManualPix?> ManualPixAsync(Seller seller, CancellationToken cancellationToken)
    {
        var sellerId = seller.PublicId;

        return manualPixes.Query().FirstOrDefaultAsync(x => x.Seller.PublicId == sellerId, cancellationToken);
    }

    /// <summary>
    ///     UC-24 step 2 and AF-01 (FR-CK-19): manual Pix is offered only when the seller turned it on, the currency is
    ///     BRL and no Pix payment account is available, on a checkout that takes a payment (FR-CK-21) of a seller that
    ///     may be paid (FR-PL-12), and when money is due now: with a trial still to have, or a total of zero, there is
    ///     no amount for the code to carry. A Pix payment account is available when <paramref name="methods" />, the
    ///     methods the active accounts of the seller's orders take in the currency (FR-CK-09), has Pix; when Pix through
    ///     an account is built (UC-21), an account that failed the checkout is to leave that list.
    /// </summary>
    public async Task<bool> ManualPixOfferedAsync(Checkout checkout, IReadOnlyList<PaymentMethodKind> methods,
        CancellationToken cancellationToken) =>
        checkout.Currency == "BRL" &&
        !methods.Contains(PaymentMethodKind.Pix) &&
        checkout.CanPay(Now) &&
        checkout.Seller.State != SellerState.Suspended &&
        await ManualPixAsync(checkout.Seller, cancellationToken) is { On: true } &&
        checkout.ChargesNow(await CustomerAsync(checkout, cancellationToken));

    /// <summary>
    ///     UC-24 step 4: the BR Code of the manual Pix payment the checkout waits for, with the seller's key, name and
    ///     city as they are now. They are kept while manual Pix is off, so a payment already Pending keeps its code
    ///     (UC-11 AF-03).
    /// </summary>
    public async Task<ManualPixChargeView?> ManualPixChargeAsync(Checkout checkout,
        CancellationToken cancellationToken)
    {
        if (!checkout.AwaitsManualPix || checkout.Bill is not { } bill ||
            await ManualPixAsync(checkout.Seller, cancellationToken) is not { } manualPix)
        {
            return null;
        }

        var reference = checkout.ConfirmationId!;

        return new ManualPixChargeView(
            BrCode.Build(manualPix.PixKey, manualPix.ReceiverName, manualPix.ReceiverCity, bill.Total, reference),
            reference, bill.Total);
    }

    public async Task<CheckoutPageView> ViewAsync(Checkout checkout, CancellationToken cancellationToken)
    {
        var methods = await MethodsAsync(checkout, cancellationToken);

        return CheckoutPageView.From(checkout, methods, Now,
            await ManualPixOfferedAsync(checkout, methods, cancellationToken),
            await ManualPixChargeAsync(checkout, cancellationToken));
    }
}
