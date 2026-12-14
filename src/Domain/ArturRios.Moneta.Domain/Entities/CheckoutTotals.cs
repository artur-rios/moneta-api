namespace ArturRios.Moneta.Domain.Entities;

/// <summary>
///     What a checkout costs in one currency (FR-CK-06): the price's amount times the quantity, less the coupon. A
///     percentage is rounded half up to the minor unit; a fixed amount counts only in its own currency; the discount
///     never passes the subtotal (FR-CP-05).
/// </summary>
public sealed record CheckoutTotals(long UnitAmount, long Subtotal, long Discount, long Total)
{
    /// <returns><see langword="null" /> when the price has no amount in <paramref name="currency" /> (FR-CK-08).</returns>
    public static CheckoutTotals? For(Price price, int quantity, Coupon? coupon, string currency)
    {
        var unit = currency switch
        {
            "BRL" => price.AmountBrl,
            "USD" => price.AmountUsd,
            _ => null
        };

        if (unit is not { } amount)
        {
            return null;
        }

        var subtotal = amount * quantity;
        var discount = coupon switch
        {
            { PercentOff: { } percent } =>
                (long)Math.Round(subtotal * percent / 100m, MidpointRounding.AwayFromZero),
            { AmountOff: { } off } when coupon.Currency == currency => off,
            _ => 0
        };
        discount = Math.Min(discount, subtotal);

        return new CheckoutTotals(amount, subtotal, discount, subtotal - discount);
    }
}
