using ArturRios.Data.Relational.Core.Interfaces;
using ArturRios.Mediator.Command.Interfaces;
using ArturRios.Moneta.Command.Input;
using ArturRios.Moneta.Command.Output;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Shared.Messages;
using ArturRios.Moneta.Shared.Payments;
using ArturRios.Moneta.Shared.Sellers;
using ArturRios.Output;
using Microsoft.EntityFrameworkCore;

namespace ArturRios.Moneta.Command.Handlers;

/// <summary>
///     UC-10 step 2: an Owner replaces a payment account's credentials, its webhook secret included (FR-PA-10). They
///     pass the checks a connection's do (<see cref="PaymentCredentialCheck" />), and the old ones are kept unless they
///     all pass (AF-03, AF-04); what the account serves follows the new ones, and its orders with it.
/// </summary>
public class ReplacePaymentCredentialsCommandHandler(
    SellerAccess access,
    IPaymentGatewayCatalog catalog,
    IAsyncReadOnlyRepository<PaymentAccount, long> accounts,
    PaymentCredentialCheck check,
    IPaymentAccountConnections connections,
    IPaymentNotificationAddresses addresses,
    TimeProvider clock) : ICommandHandlerAsync<ReplacePaymentCredentialsCommand, PaymentAccountCommandOutput>
{
    public async Task<DataOutput<PaymentAccountCommandOutput?>> HandleAsync(ReplacePaymentCredentialsCommand command,
        CancellationToken cancellationToken = default)
    {
        var output = DataOutput<PaymentAccountCommandOutput?>.New;

        // AF-01, AF-07.
        var allowed = await access.CheckAsync(command.SellerId, command.ActingIdentityId,
            SellerPermission.ManagePaymentAccounts, cancellationToken);

        if (!allowed.Allowed)
        {
            return output.WithErrors(allowed.Errors);
        }

        var seller = allowed.Member!.Seller;

        // AF-02.
        if (await PaymentAccountChanges.FindAsync(accounts, seller, command.AccountId, cancellationToken) is not
            { } existing)
        {
            return output.WithError(PaymentAccountMessages.AccountNotFound);
        }

        if (catalog.Find(existing.Company) is not { } factory)
        {
            return output.WithError(PaymentAccountMessages.CompanyUnknown);
        }

        // AF-03, AF-04 (FR-PA-03).
        var (credentials, errors) =
            await check.CheckAsync(existing.Company, factory, command.Credentials, cancellationToken);

        if (credentials is null)
        {
            return output.WithErrors(errors);
        }

        PaymentAccount? replaced = null;

        if (!await connections.ChangeAsync(seller, existing.PublicId, account =>
            {
                account.ReplaceCredentials(credentials.Protected, credentials.KeyVersion, credentials.Hints,
                    credentials.Methods, credentials.Currencies, command.ActingIdentityId, clock.GetUtcNow());
                replaced = account;
            }, cancellationToken))
        {
            return output.WithError(PaymentAccountMessages.AccountNotFound);
        }

        return output.WithData(PaymentAccountCommandOutput.From(PaymentAccountView.From(replaced!, catalog, addresses)))
            .WithMessage(PaymentAccountMessages.CredentialsReplaced);
    }
}

/// <summary>
///     UC-10 steps 3 to 6: an Owner removes a payment account. It leaves every payment order and is kept, removed, so
///     the payments made through it keep it (FR-PA-11, FR-PA-13).
/// </summary>
public class RemovePaymentAccountCommandHandler(
    SellerAccess access,
    IPaymentGatewayCatalog catalog,
    IAsyncReadOnlyRepository<PaymentAccount, long> accounts,
    IPaymentAccountConnections connections,
    IPaymentNotificationAddresses addresses,
    TimeProvider clock) : ICommandHandlerAsync<RemovePaymentAccountCommand, PaymentAccountCommandOutput>
{
    public async Task<DataOutput<PaymentAccountCommandOutput?>> HandleAsync(RemovePaymentAccountCommand command,
        CancellationToken cancellationToken = default)
    {
        var output = DataOutput<PaymentAccountCommandOutput?>.New;

        // AF-01, AF-07.
        var allowed = await access.CheckAsync(command.SellerId, command.ActingIdentityId,
            SellerPermission.ManagePaymentAccounts, cancellationToken);

        if (!allowed.Allowed)
        {
            return output.WithErrors(allowed.Errors);
        }

        var seller = allowed.Member!.Seller;

        // AF-02.
        if (await PaymentAccountChanges.FindAsync(accounts, seller, command.AccountId, cancellationToken) is null)
        {
            return output.WithError(PaymentAccountMessages.AccountNotFound);
        }

        PaymentAccount? removed = null;

        if (!await connections.ChangeAsync(seller, command.AccountId, account =>
            {
                account.Remove(command.ActingIdentityId, clock.GetUtcNow());
                removed = account;
            }, cancellationToken))
        {
            return output.WithError(PaymentAccountMessages.AccountNotFound);
        }

        return output.WithData(PaymentAccountCommandOutput.From(PaymentAccountView.From(removed!, catalog, addresses)))
            .WithMessage(PaymentAccountMessages.Removed);
    }
}

internal static class PaymentAccountChanges
{
    /// <summary>The seller's active account <paramref name="id" />; a removed one is not found (AF-02).</summary>
    public static Task<PaymentAccount?> FindAsync(IAsyncReadOnlyRepository<PaymentAccount, long> accounts,
        Seller seller, Guid id, CancellationToken cancellationToken) =>
        accounts.Query().FirstOrDefaultAsync(x => x.PublicId == id && x.Seller.PublicId == seller.PublicId &&
                                                  x.State == PaymentAccountState.Active, cancellationToken);
}
