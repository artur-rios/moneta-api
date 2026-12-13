using System.Text.Json;
using ArturRios.Billing.Gateway;
using ArturRios.Data.Relational.Core.Interfaces;
using ArturRios.Mediator.Command.Interfaces;
using ArturRios.Moneta.Command.Input;
using ArturRios.Moneta.Command.Output;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Shared.Messages;
using ArturRios.Moneta.Shared.Payments;
using ArturRios.Moneta.Shared.Secrets;
using ArturRios.Moneta.Shared.Sellers;
using ArturRios.Output;
using Microsoft.EntityFrameworkCore;

namespace ArturRios.Moneta.Command.Handlers;

/// <summary>
///     UC-08: an Owner connects the seller's account at a payment company (FR-PA-01 to FR-PA-08). The credentials are
///     checked with the company before anything is saved, stored encrypted, and shown back by their last four
///     characters at most.
/// </summary>
public class ConnectPaymentAccountCommandHandler(
    SellerAccess access,
    IPaymentGatewayCatalog catalog,
    IAsyncReadOnlyRepository<PaymentAccount, long> accounts,
    IPaymentCredentialModes modes,
    ISecretProtector protector,
    IPaymentAccountConnections connections,
    IPaymentNotificationAddresses addresses,
    TimeProvider clock) : ICommandHandlerAsync<ConnectPaymentAccountCommand, PaymentAccountCommandOutput>
{
    /// <summary>The currencies the first release takes (System Requirements Document §1.2).</summary>
    private static readonly string[] s_currencies = ["BRL", "USD"];

    public async Task<DataOutput<PaymentAccountCommandOutput?>> HandleAsync(ConnectPaymentAccountCommand command,
        CancellationToken cancellationToken = default)
    {
        var output = DataOutput<PaymentAccountCommandOutput?>.New;

        // Step 3, AF-01, AF-08.
        var allowed = await access.CheckAsync(command.SellerId, command.ActingIdentityId,
            SellerPermission.ManagePaymentAccounts, cancellationToken);

        if (!allowed.Allowed)
        {
            return output.WithErrors(allowed.Errors);
        }

        if (string.IsNullOrWhiteSpace(command.Company))
        {
            return output.WithError(PaymentAccountMessages.CompanyRequired);
        }

        var company = command.Company.Trim();
        var factory = catalog.Find(company);

        if (factory is null)
        {
            return output.WithError(PaymentAccountMessages.CompanyUnknown);
        }

        var seller = allowed.Member!.Seller;

        // Step 3, AF-02 (FR-PA-02); checked again under the seller's lock when saving.
        if (await accounts.Query().AnyAsync(x => x.Seller.PublicId == seller.PublicId && x.Company == company &&
                                                 x.State == PaymentAccountState.Active, cancellationToken))
        {
            return output.WithError(PaymentAccountMessages.CompanyTaken);
        }

        // Step 2, AF-03: every field the company asks for, and nothing else.
        var missing = factory.CredentialFields
            .Where(field => string.IsNullOrWhiteSpace(command.Credentials?.GetValueOrDefault(field.Name)))
            .Select(field => PaymentAccountMessages.CredentialRequired(field.Label))
            .ToList();

        if (missing.Count > 0)
        {
            return output.WithErrors(missing);
        }

        var credentials = factory.CredentialFields.ToDictionary(field => field.Name,
            field => command.Credentials![field.Name]!.Trim(), StringComparer.Ordinal);
        var created = factory.Create(credentials);

        if (created.Value is not { } gateway)
        {
            return output.WithError(created.Message ?? PaymentAccountMessages.CredentialsRejected);
        }

        // AF-06.
        var mode = modes.ModeOf(company, credentials);

        if (mode == PaymentCredentialMode.Live && !modes.Production)
        {
            return output.WithError(PaymentAccountMessages.LiveCredentialsOutsideProduction);
        }

        if (mode == PaymentCredentialMode.Sandbox && modes.Production)
        {
            return output.WithError(PaymentAccountMessages.SandboxCredentialsInProduction);
        }

        // Step 4, AF-04, AF-05 (FR-PA-03).
        var check = await gateway.CheckCredentialsAsync(cancellationToken);

        switch (check.Outcome)
        {
            case GatewayOutcomes.Unavailable:
                return output.WithError(PaymentAccountMessages.CompanyUnavailable);
            case not GatewayOutcomes.Succeeded:
            case GatewayOutcomes.Succeeded when !check.Value:
                return output.WithError(PaymentAccountMessages.CredentialsRejected);
        }

        // Step 5 (FR-PA-07): the first release takes cards only, in BRL and USD.
        List<PaymentMethodKind> methods = gateway is ICardGateway ? [PaymentMethodKind.Card] : [];
        var currencies = s_currencies.Where(gateway.Currencies.Contains).ToList();

        if (methods.Count == 0 || currencies.Count == 0)
        {
            return output.WithError(PaymentAccountMessages.NothingToServe);
        }

        // Step 5 (FR-PA-04, FR-PA-05).
        var hints = factory.CredentialFields.ToDictionary(field => field.Name,
            field => PaymentAccount.Hint(credentials[field.Name], field.IsSecret), StringComparer.Ordinal);
        var account = PaymentAccount.Connect(seller, company, protector.Protect(JsonSerializer.Serialize(credentials)),
            protector.CurrentVersion, hints, methods, currencies, command.ActingIdentityId, clock.GetUtcNow());

        // Step 6 (FR-PA-08).
        if (await connections.ConnectAsync(account, cancellationToken) == PaymentAccountConnection.CompanyTaken)
        {
            seller.Changes.RemoveAll(change => change.RecordId == account.PublicId);

            return output.WithError(PaymentAccountMessages.CompanyTaken);
        }

        // Step 7.
        return output.WithData(PaymentAccountCommandOutput.From(PaymentAccountView.From(account, catalog, addresses)))
            .WithMessage(PaymentAccountMessages.Connected);
    }
}
