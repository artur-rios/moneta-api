using ArturRios.Moneta.Shared.Payments;

namespace ArturRios.Moneta.Infrastructure.Payments;

/// <summary>
///     <see cref="IPaymentCredentialModes" /> by each company's own key prefixes, where its credentials show the mode
///     (UC-08 AF-06): a company with no rule here is <see cref="PaymentCredentialMode.Unknown" />, and taken anywhere.
/// </summary>
/// <param name="production">Whether this deployment is production (<c>ASPNETCORE_ENVIRONMENT=Production</c>).</param>
public sealed class PaymentCredentialModes(bool production) : IPaymentCredentialModes
{
    /// <summary>Stripe's secret and restricted keys say their mode: <c>sk_live_</c>, <c>rk_test_</c> and so on.</summary>
    private static readonly Dictionary<string, Func<IReadOnlyDictionary<string, string>, PaymentCredentialMode>> s_rules =
        new(StringComparer.Ordinal)
        {
            ["stripe"] = credentials => credentials.GetValueOrDefault("api_key") switch
            {
                { } key when key.StartsWith("sk_live_", StringComparison.Ordinal) ||
                             key.StartsWith("rk_live_", StringComparison.Ordinal) => PaymentCredentialMode.Live,
                { } key when key.StartsWith("sk_test_", StringComparison.Ordinal) ||
                             key.StartsWith("rk_test_", StringComparison.Ordinal) => PaymentCredentialMode.Sandbox,
                _ => PaymentCredentialMode.Unknown
            }
        };

    public bool Production => production;

    public PaymentCredentialMode ModeOf(string company, IReadOnlyDictionary<string, string> credentials) =>
        s_rules.TryGetValue(company, out var rule) ? rule(credentials) : PaymentCredentialMode.Unknown;
}
