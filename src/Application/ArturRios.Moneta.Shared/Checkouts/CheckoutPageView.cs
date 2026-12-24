using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Shared.Apps;

namespace ArturRios.Moneta.Shared.Checkouts;

/// <summary>
///     What the checkout page shows (UC-20 step 1, FR-CK-06): the product, the price, the quantity, the discount and the
///     total, and what the customer may do. Anyone holding the checkout's public identifier reads it (FR-AU-13).
/// </summary>
public sealed record CheckoutPageView(
    Guid Id,
    CheckoutState State,
    string SellerName,
    bool SellerSuspended,
    string ProductName,
    string? ProductDescription,
    ProductKind ProductKind,
    PriceInterval? Interval,
    int? TrialDays,
    bool PerSeat,
    int Quantity,
    IReadOnlyList<AppAmount> Amounts,
    string? CouponCode,
    string? Currency,
    long? Subtotal,
    long? Discount,
    long? Total,
    string? Email,
    bool EmailFixed,
    bool EmailCodeSent,
    int? EmailCodeTriesLeft,
    string? CustomerName,
    string? BillingCountry,
    bool TaxNumberRequired,
    bool CouponCodesAllowed,
    IReadOnlyList<PaymentMethodKind> Methods,
    string? FailureCode,
    string SuccessUrl,
    string CancelUrl,
    DateTimeOffset ExpiresAt)
{
    /// <param name="checkout">With its seller, price and product, coupon and customer loaded.</param>
    /// <param name="methods">The methods offered for its currency (FR-CK-09).</param>
    /// <param name="now">To show an Open or Failed checkout past its expiry as Expired.</param>
    public static CheckoutPageView From(Checkout checkout, IReadOnlyList<PaymentMethodKind> methods, DateTimeOffset now)
    {
        var totals = checkout.Totals;
        var price = checkout.Price;

        return new CheckoutPageView(checkout.PublicId, checkout.StateAt(now), checkout.Seller.Name,
            checkout.Seller.State == SellerState.Suspended, price.Product.Name, price.Product.Description,
            price.Product.Kind, price.Interval, price.TrialDays, price.PerSeat, checkout.Quantity,
            AppPriceView.From(price).Amounts, checkout.Coupon?.Code, checkout.Currency, totals?.Subtotal,
            totals?.Discount, totals?.Total, checkout.Email ?? checkout.Customer?.Email, checkout.EmailFixed,
            checkout.EmailCodeSent, checkout.EmailCodeSent ? checkout.EmailCodeTriesLeft : null, checkout.CustomerName,
            checkout.BillingCountry, checkout.Seller.InvoicesOn, checkout.Seller.CustomerCouponCodes, methods,
            checkout.FailureCode, checkout.SuccessUrl, checkout.CancelUrl, checkout.ExpiresAt);
    }
}

/// <summary>
///     What the page needs to show a company's card fields (FR-CK-11, FR-CK-33): the company, which picks the widget,
///     its public key and options, and what the entry is for.
/// </summary>
public sealed record CardEntryView(
    string Company,
    string ClientKey,
    IReadOnlyDictionary<string, string> ClientData,
    string Mode,
    long Amount,
    string Currency);
