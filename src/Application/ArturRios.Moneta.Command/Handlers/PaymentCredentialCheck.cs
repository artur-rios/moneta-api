using System.Text.Json;
using ArturRios.Billing.Gateway;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Shared.Messages;
using ArturRios.Moneta.Shared.Payments;
using ArturRios.Moneta.Shared.Secrets;

namespace ArturRios.Moneta.Command.Handlers;

/// <summary>Credentials a company accepted, ready to store: encrypted, with their hints and what they serve.</summary>
public sealed record CheckedCredentials(
    string Protected,
    int KeyVersion,
    IReadOnlyDictionary<string, string> Hints,
    IReadOnlyList<PaymentMethodKind> Methods,
    IReadOnlyList<string> Currencies);

/// <summary>
///     The checks credentials pass before an account is connected (UC-08) or its credentials replaced (UC-10), in this
///     order: every field the company asks for is filled (400 naming each), the company's package accepts their format
///     (400), they are not live outside production nor a sandbox's in production (422), the company accepts them (422,
///     or 503 when it cannot be reached), and they serve a card in BRL or USD (422).
/// </summary>
public sealed class PaymentCredentialCheck(IPaymentCredentialModes modes, ISecretProtector protector)
{
    /// <summary>The currencies the first release takes (System Requirements Document §1.2).</summary>
    private static readonly string[] s_currencies = ["BRL", "USD"];

    public async Task<(CheckedCredentials? Checked, IReadOnlyList<string> Errors)> CheckAsync(string company,
        IPaymentGatewayFactory factory, IReadOnlyDictionary<string, string?>? given,
        CancellationToken cancellationToken)
    {
        // Every field the company asks for, and nothing else.
        var missing = factory.CredentialFields
            .Where(field => string.IsNullOrWhiteSpace(given?.GetValueOrDefault(field.Name)))
            .Select(field => PaymentAccountMessages.CredentialRequired(field.Label))
            .ToList();

        if (missing.Count > 0)
        {
            return (null, missing);
        }

        var credentials = factory.CredentialFields.ToDictionary(field => field.Name,
            field => given![field.Name]!.Trim(), StringComparer.Ordinal);
        var created = factory.Create(credentials);

        if (created.Value is not { } gateway)
        {
            return (null, [created.Message ?? PaymentAccountMessages.CredentialsRejected]);
        }

        var mode = modes.ModeOf(company, credentials);

        if (mode == PaymentCredentialMode.Live && !modes.Production)
        {
            return (null, [PaymentAccountMessages.LiveCredentialsOutsideProduction]);
        }

        if (mode == PaymentCredentialMode.Sandbox && modes.Production)
        {
            return (null, [PaymentAccountMessages.SandboxCredentialsInProduction]);
        }

        // FR-PA-03.
        var check = await gateway.CheckCredentialsAsync(cancellationToken);

        switch (check.Outcome)
        {
            case GatewayOutcomes.Unavailable:
                return (null, [PaymentAccountMessages.CompanyUnavailable]);
            case not GatewayOutcomes.Succeeded:
            case GatewayOutcomes.Succeeded when !check.Value:
                return (null, [PaymentAccountMessages.CredentialsRejected]);
        }

        // FR-PA-07: the first release takes cards only, in BRL and USD.
        List<PaymentMethodKind> methods = gateway is ICardGateway ? [PaymentMethodKind.Card] : [];
        List<string> currencies = [.. s_currencies.Where(gateway.Currencies.Contains)];

        if (methods.Count == 0 || currencies.Count == 0)
        {
            return (null, [PaymentAccountMessages.NothingToServe]);
        }

        // FR-PA-04, FR-PA-05.
        var hints = factory.CredentialFields.ToDictionary(field => field.Name,
            field => PaymentAccount.Hint(credentials[field.Name], field.IsSecret), StringComparer.Ordinal);

        return (new CheckedCredentials(protector.Protect(JsonSerializer.Serialize(credentials)),
            protector.CurrentVersion, hints, methods, currencies), []);
    }
}
