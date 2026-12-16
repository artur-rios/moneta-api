using ArturRios.Billing.Gateway;
using ArturRios.Data.Relational.Core.Interfaces;
using ArturRios.Mediator.Command;
using ArturRios.Mediator.Command.Interfaces;
using ArturRios.Moneta.Command.Input;
using ArturRios.Moneta.Command.Output;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Shared.Messages;
using ArturRios.Moneta.Shared.Payments;
using ArturRios.Output;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace ArturRios.Moneta.Command.Handlers;

/// <summary>
///     FR-GW-07 – FR-GW-13: a notification at an account's own address is verified by the account's gateway, under its
///     webhook secret for Stripe (FR-GW-08), and its event applied at most once, by the company's id for it. One that
///     fails verification changes nothing (AF-09). Its body is neither stored nor logged (NFR-08, IR-27).
/// </summary>
public class ReceiveNotificationCommandHandler(
    IAsyncRepository<PaymentAccount, long> accounts,
    IAsyncRepository<CompanyNotification, long> notifications,
    IPaymentGateways gateways,
    CheckoutPayments payments,
    Renewals renewals,
    MethodSetups setups,
    MethodRemovals removals,
    MethodUpdates updates,
    Refunds refunds,
    Disputes disputes,
    TimeProvider clock,
    ILogger<ReceiveNotificationCommandHandler> logger)
    : ICommandHandlerAsync<ReceiveNotificationCommand, NotificationCommandOutput>
{
    public async Task<DataOutput<NotificationCommandOutput?>> HandleAsync(ReceiveNotificationCommand command,
        CancellationToken cancellationToken = default)
    {
        var output = DataOutput<NotificationCommandOutput?>.New;
        var account = await accounts.Query()
            .FirstOrDefaultAsync(x => x.PublicId == command.AccountId, cancellationToken);

        if (account is null || !string.Equals(account.Company, command.Company, StringComparison.Ordinal))
        {
            logger.LogWarning("Notification refused: no {Company} account has this address", command.Company);

            return output.WithError(NotificationMessages.AccountNotFound);
        }

        if (gateways.Gateway(account) is not { } gateway)
        {
            logger.LogWarning("Notification for account {Account} not verified: its gateway cannot be created",
                account.PublicId);

            return output.WithError(NotificationMessages.Unavailable);
        }

        var now = clock.GetUtcNow();
        var read = await gateway.ReadNotificationAsync(
            new GatewayNotification { Headers = command.Headers, Body = command.Body }, now, cancellationToken);

        switch (read.Outcome)
        {
            case NotificationOutcomes.Refused:
                logger.LogWarning("Notification for account {Account} refused: it failed verification",
                    account.PublicId);

                return output.WithError(NotificationMessages.Refused);

            case NotificationOutcomes.Unavailable:
                return output.WithError(NotificationMessages.Unavailable);

            case NotificationOutcomes.Ignored:
                return output.WithData(new NotificationCommandOutput()).WithMessage(NotificationMessages.Ignored);
        }

        var @event = read.Event!;

        if (@event.EventId.Length > CompanyNotification.EventIdMaxLength)
        {
            logger.LogWarning("Notification for account {Account} refused: its event id is too long", account.PublicId);

            return output.WithError(NotificationMessages.Refused);
        }

        var accountId = account.Id;
        var received = await notifications.Query()
            .FirstOrDefaultAsync(x => x.PaymentAccount.Id == accountId && x.CompanyEventId == @event.EventId,
                cancellationToken);

        // FR-GW-13: a repeat of an applied event changes nothing.
        if (received?.AppliedAt is not null)
        {
            return output.WithData(new NotificationCommandOutput { Applied = true })
                .WithMessage(NotificationMessages.Applied);
        }

        // A dispute (UC-35), a refund (UC-34), a subscription bill's payment (UC-26 AF-03), a card being added
        // (UC-31), removed (UC-32 AF-01) or updated (UC-31 AF-11), else a checkout's (UC-20).
        var application = await disputes.ApplyAsync(account, @event, cancellationToken) ??
                          await refunds.ApplyAsync(account, @event, cancellationToken) ??
                          await renewals.ApplyAsync(account, @event, cancellationToken) ??
                          await setups.ApplyAsync(account, @event, cancellationToken) ??
                          await removals.ApplyAsync(account, @event, cancellationToken) ??
                          await updates.ApplyAsync(account, @event, cancellationToken) ??
                          await payments.ApplyAsync(account, @event, cancellationToken);

        if (received is null)
        {
            received = CompanyNotification.Receive(account, @event.EventId, now);

            if (application == EventApplication.Applied)
            {
                received.Applied(clock.GetUtcNow());
            }

            // A repeat arriving meanwhile already recorded it: the event was applied once all the same.
            await notifications.CreateAsync(received, CancellationToken.None);
        }
        else if (application == EventApplication.Applied)
        {
            received.Applied(clock.GetUtcNow());
            await notifications.UpdateAsync(received, CancellationToken.None);
        }

        logger.LogInformation("Notification {Type} for account {Account}: {Application}", @event.Type,
            account.PublicId, application);

        return application switch
        {
            EventApplication.Later => output.WithError(NotificationMessages.Unavailable),
            EventApplication.Unhandled => output.WithData(new NotificationCommandOutput())
                .WithMessage(NotificationMessages.Ignored),
            _ => output.WithData(new NotificationCommandOutput { Applied = true })
                .WithMessage(NotificationMessages.Applied)
        };
    }
}
