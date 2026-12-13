using ArturRios.Billing.Gateway;

namespace ArturRios.Moneta.Shared.Payments;

/// <summary>
///     The payment companies Moneta can take payments through: one <see cref="IPaymentGatewayFactory" /> per company,
///     from its gateway package (IR-05). A payment account's gateway is created through its company's factory, from the
///     account's decrypted credentials, whenever it is needed; nothing here knows a company by name.
/// </summary>
public interface IPaymentGatewayCatalog
{
    /// <summary>The companies' names, as their factories give them, in registration order.</summary>
    IReadOnlyList<string> Companies { get; }

    /// <summary>The factory of <paramref name="company" />, or <see langword="null" /> when no package is registered for it.</summary>
    IPaymentGatewayFactory? Find(string company);
}
