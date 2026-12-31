using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;

namespace ArturRios.Moneta.Shared.Payments;

/// <summary>
///     A manual Pix payment as the seller area shows it (UC-24 step 6): what a member needs to find the money in the
///     seller's bank account, its amount and reference, who is paying and for what, and where its checkout stands.
/// </summary>
/// <param name="Id">The payment's public identifier, which the confirmation and the rejection name.</param>
/// <param name="Amount">In the currency's minor units.</param>
/// <param name="Reference">The reference its BR Code carries, as the seller's bank shows it.</param>
/// <param name="State">Pending until a member confirms it (Succeeded) or rejects it (Failed).</param>
/// <param name="CheckoutState">
///     Processing while the checkout waits for this payment. Expired or Canceled once it ended: confirming the payment
///     then records it, and the money must be returned outside Moneta (FR-CK-31).
/// </param>
/// <param name="ReturnOutsideMoneta">
///     The payment was confirmed after its checkout ended, so it paid for nothing: the seller returns the money to the
///     customer outside Moneta (FR-CK-31).
/// </param>
public sealed record ManualPixPaymentView(
    Guid Id,
    long Amount,
    string Currency,
    string? Reference,
    PaymentState State,
    DateTimeOffset CreatedAt,
    DateTimeOffset? SettledAt,
    Guid CustomerId,
    string? CustomerName,
    string? CustomerEmail,
    string? ProductName,
    CheckoutState? CheckoutState,
    DateTimeOffset? CheckoutExpiresAt,
    bool ReturnOutsideMoneta)
{
    /// <param name="payment">With its bill and the bill's customer loaded.</param>
    /// <param name="checkout">The checkout it pays, with its price and product loaded.</param>
    public static ManualPixPaymentView From(Payment payment, Checkout? checkout) => new(payment.PublicId,
        payment.Amount, payment.Bill.Currency, payment.CompanyReference, payment.State, payment.CreatedAt,
        payment.SettledAt, payment.Bill.Customer.PublicId, payment.Bill.Customer.Name, payment.Bill.Customer.Email,
        checkout?.Price.Product.Name, checkout?.State, checkout?.ExpiresAt, payment.ReturnOutsideMoneta);
}
