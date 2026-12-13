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
    PaymentCredentialCheck check,
    IPaymentAccountConnections connections,
    IPaymentNotificationAddresses addresses,
    TimeProvider clock) : ICommandHandlerAsync<ConnectPaymentAccountCommand, PaymentAccountCommandOutput>
{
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

        // Steps 2 to 5, AF-03 to AF-06.
        var (credentials, errors) = await check.CheckAsync(company, factory, command.Credentials, cancellationToken);

        if (credentials is null)
        {
            return output.WithErrors(errors);
        }

        var account = PaymentAccount.Connect(seller, company, credentials.Protected, credentials.KeyVersion,
            credentials.Hints, credentials.Methods, credentials.Currencies, command.ActingIdentityId,
            clock.GetUtcNow());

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
