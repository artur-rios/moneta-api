using ArturRios.Billing.Gateway;
using ArturRios.Moneta.Shared.Payments;

namespace ArturRios.Moneta.Infrastructure.Payments;

/// <summary><see cref="IPaymentGatewayCatalog" /> over every registered <see cref="IPaymentGatewayFactory" />.</summary>
public sealed class PaymentGatewayCatalog : IPaymentGatewayCatalog
{
    private readonly Dictionary<string, IPaymentGatewayFactory> _factories = new(StringComparer.Ordinal);

    /// <exception cref="InvalidOperationException">Two factories name the same company: a registration mistake.</exception>
    public PaymentGatewayCatalog(IEnumerable<IPaymentGatewayFactory> factories)
    {
        List<string> companies = [];

        foreach (var factory in factories)
        {
            if (!_factories.TryAdd(factory.Company, factory))
            {
                throw new InvalidOperationException(
                    $"Two payment gateway factories are registered for the company '{factory.Company}'.");
            }

            companies.Add(factory.Company);
        }

        Companies = companies;
    }

    public IReadOnlyList<string> Companies { get; }

    public IPaymentGatewayFactory? Find(string company) => _factories.GetValueOrDefault(company);
}
