using ArturRios.Billing.Gateway;
using ArturRios.Moneta.Domain.Entities;

namespace ArturRios.Moneta.Shared.Payments;

/// <summary>A payment account's gateway, created from its stored credentials by its company's factory (FR-GW-01).</summary>
public interface IPaymentGateways
{
    /// <returns>
    ///     The account's card gateway, or <see langword="null" /> when its company is not registered, its credentials
    ///     cannot be read, or its gateway takes no cards.
    /// </returns>
    ICardGateway? CardGateway(PaymentAccount account);
}
