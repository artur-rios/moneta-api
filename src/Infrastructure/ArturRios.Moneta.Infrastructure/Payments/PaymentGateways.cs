using System.Text.Json;
using ArturRios.Billing.Gateway;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Shared.Payments;
using ArturRios.Moneta.Shared.Secrets;

namespace ArturRios.Moneta.Infrastructure.Payments;

/// <summary>
///     <see cref="IPaymentGateways" />: the account's credentials are read back with the key they were protected with
///     (NFR-04) and handed to its company's factory; they never leave this call.
/// </summary>
public sealed class PaymentGateways(IPaymentGatewayCatalog catalog, ISecretProtector protector) : IPaymentGateways
{
    public ICardGateway? CardGateway(PaymentAccount account) => Gateway(account) as ICardGateway;

    public IPaymentGateway? Gateway(PaymentAccount account)
    {
        if (catalog.Find(account.Company) is not { } factory)
        {
            return null;
        }

        Dictionary<string, string>? credentials;

        try
        {
            credentials = JsonSerializer.Deserialize<Dictionary<string, string>>(protector.Unprotect(account.Credentials));
        }
        catch (Exception exception) when (exception is JsonException or FormatException or InvalidOperationException
                                              or System.Security.Cryptography.CryptographicException)
        {
            return null;
        }

        return credentials is null ? null : factory.Create(credentials).Value;
    }
}
