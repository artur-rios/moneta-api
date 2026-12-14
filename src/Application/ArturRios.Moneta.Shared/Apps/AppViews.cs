using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;

namespace ArturRios.Moneta.Shared.Apps;

/// <summary>An amount in one currency, in minor units (System Requirements Document §5.11).</summary>
public sealed record AppAmount(string Currency, long Amount);

/// <summary>The App API's Price (§5.11): one amount per currency it has.</summary>
public sealed record AppPriceView(
    Guid Id,
    Guid ProductId,
    IReadOnlyList<AppAmount> Amounts,
    PriceInterval? Interval,
    int? TrialDays,
    bool PerSeat)
{
    public static AppPriceView From(Price price)
    {
        List<AppAmount> amounts = [];

        if (price.AmountBrl is { } brl)
        {
            amounts.Add(new AppAmount("BRL", brl));
        }

        if (price.AmountUsd is { } usd)
        {
            amounts.Add(new AppAmount("USD", usd));
        }

        return new AppPriceView(price.PublicId, price.Product.PublicId, amounts, price.Interval, price.TrialDays,
            price.PerSeat);
    }
}

/// <summary>The App API's Product (§5.11), with its prices not archived.</summary>
public sealed record AppProductView(
    Guid Id,
    string Name,
    string? Description,
    ProductKind Kind,
    IReadOnlyList<AppPriceView> Prices)
{
    public static AppProductView From(Product product, IEnumerable<Price> prices) =>
        new(product.PublicId, product.Name, product.Description, product.Kind, [.. prices.Select(AppPriceView.From)]);
}

/// <summary>The App API's Checkout (§5.11); every field is always present, <c>null</c> when not set.</summary>
public sealed record AppCheckoutView(
    Guid Id,
    Uri Url,
    CheckoutState State,
    Guid PriceId,
    int Quantity,
    string? CouponCode,
    Guid? CustomerId,
    string? Email,
    string? Reference,
    IReadOnlyDictionary<string, string> Metadata,
    string? Currency,
    long? Total,
    string SuccessUrl,
    string CancelUrl,
    DateTimeOffset ExpiresAt,
    Guid? SubscriptionId,
    Guid? BillId)
{
    /// <param name="checkout">The checkout, with its price, coupon and customer loaded.</param>
    /// <param name="url">Its page (FR-CK-05).</param>
    public static AppCheckoutView From(Checkout checkout, Uri url) => new(checkout.PublicId, url, checkout.State,
        checkout.Price.PublicId, checkout.Quantity, checkout.Coupon?.Code, checkout.Customer?.PublicId,
        checkout.Email, checkout.Reference, checkout.MetadataEntries, checkout.Currency, null, checkout.SuccessUrl,
        checkout.CancelUrl, checkout.ExpiresAt, null, null);
}
