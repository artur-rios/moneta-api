using ArturRios.Data.Relational.Core.Interfaces;
using ArturRios.Mediator.Command.Interfaces;
using ArturRios.Moneta.Command.Input;
using ArturRios.Moneta.Command.Output;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Shared.Apps;
using ArturRios.Moneta.Shared.Data;
using ArturRios.Moneta.Shared.Messages;
using ArturRios.Moneta.Shared.Sellers;
using ArturRios.Output;

namespace ArturRios.Moneta.Command.Handlers;

/// <summary>
///     UC-29: a subscription is canceled at the end of its period, by default, or at once, and a cancellation at the end
///     of the period can be undone until then (BR-39). A suspended subscription gives no access to keep, so it is
///     canceled at once whoever asks (AF-03). Leaving stays open to the customer of a suspended seller.
/// </summary>
public sealed class SubscriptionCancellations(
    Renewals renewals,
    IAsyncRepository<Subscription, long> subscriptions,
    IEventRecorder events,
    ITransactions transactions,
    TimeProvider clock)
{
    private static DataOutput<SubscriptionChangeCommandOutput?> New => DataOutput<SubscriptionChangeCommandOutput?>.New;

    /// <summary>Steps 2 to 4.</summary>
    public async Task<DataOutput<SubscriptionChangeCommandOutput?>> CancelAsync(Subscription subscription,
        CancelTiming timing, CancellationToken cancellationToken)
    {
        // AF-01 (FR-SB-29).
        if (subscription.State == SubscriptionState.Canceled)
        {
            return New.WithError(SubscriptionChangeMessages.AlreadyCanceled);
        }

        // Step 3, AF-03 (FR-SB-16, FR-SB-28): its open bills voided, the app and the customer told by the renewals'
        // own ending. A refund within 7 days is the customer's to ask for (UC-33), which cancels it at once too.
        if (timing == CancelTiming.Immediately || subscription.State == SubscriptionState.Suspended)
        {
            return await renewals.CancelNowAsync(subscription, cancellationToken)
                ? Answer(subscription, SubscriptionChangeMessages.CanceledNow)
                : New.WithError(SubscriptionChangeMessages.PaymentSettling);
        }

        // Step 2: the renewal job ends it at the period's end (UC-26 AF-04).
        if (!subscription.CancelAtPeriodEnd)
        {
            await SetAsync(subscription, true);
        }

        return Answer(subscription, SubscriptionChangeMessages.CancelsAtPeriodEnd);
    }

    /// <summary>Step 5, AF-02 (FR-SB-27).</summary>
    public async Task<DataOutput<SubscriptionChangeCommandOutput?>> UndoAsync(Subscription subscription)
    {
        if (subscription.State == SubscriptionState.Canceled)
        {
            return New.WithError(SubscriptionChangeMessages.AlreadyCanceled);
        }

        if (!subscription.CancelAtPeriodEnd || clock.GetUtcNow() >= subscription.CurrentPeriodEnd)
        {
            return New.WithError(SubscriptionChangeMessages.NothingToUndo);
        }

        await SetAsync(subscription, false);

        return Answer(subscription, SubscriptionChangeMessages.CancellationUndone);
    }

    private Task SetAsync(Subscription subscription, bool cancel) =>
        transactions.RunAsync(async () =>
        {
            subscription.SetCancelAtPeriodEnd(cancel);
            await events.RecordAsync(subscription.Seller, EventTypes.SubscriptionUpdated,
                AppSubscriptionView.From(subscription), CancellationToken.None);

            return (await subscriptions.UpdateAsync(subscription, CancellationToken.None)).Success;
        }, CancellationToken.None);

    private static DataOutput<SubscriptionChangeCommandOutput?> Answer(Subscription subscription, string message) =>
        New.WithData(new SubscriptionChangeCommandOutput { Subscription = AppSubscriptionView.From(subscription) })
            .WithMessage(message);
}

/// <summary>UC-29 by the customer, in their session (AF-04, FR-AU-12).</summary>
public class CancelCustomerSubscriptionCommandHandler(SubscriptionChanges changes, SubscriptionCancellations cancellations)
    : ICommandHandlerAsync<CancelCustomerSubscriptionCommand, SubscriptionChangeCommandOutput>
{
    public async Task<DataOutput<SubscriptionChangeCommandOutput?>> HandleAsync(
        CancelCustomerSubscriptionCommand command, CancellationToken cancellationToken = default) =>
        await changes.FindAsync(x => x.PublicId == command.SubscriptionId &&
                                     x.Customer.PublicId == command.CustomerId && x.Customer.DeletedAt == null,
                cancellationToken) is { } subscription
            ? await cancellations.CancelAsync(subscription, command.Timing, cancellationToken)
            : DataOutput<SubscriptionChangeCommandOutput?>.New.WithError(SubscriptionChangeMessages.SubscriptionNotFound);
}

/// <summary>UC-29 step 5 by the customer.</summary>
public class UncancelCustomerSubscriptionCommandHandler(
    SubscriptionChanges changes,
    SubscriptionCancellations cancellations)
    : ICommandHandlerAsync<UncancelCustomerSubscriptionCommand, SubscriptionChangeCommandOutput>
{
    public async Task<DataOutput<SubscriptionChangeCommandOutput?>> HandleAsync(
        UncancelCustomerSubscriptionCommand command, CancellationToken cancellationToken = default) =>
        await changes.FindAsync(x => x.PublicId == command.SubscriptionId &&
                                     x.Customer.PublicId == command.CustomerId && x.Customer.DeletedAt == null,
                cancellationToken) is { } subscription
            ? await cancellations.UndoAsync(subscription)
            : DataOutput<SubscriptionChangeCommandOutput?>.New.WithError(SubscriptionChangeMessages.SubscriptionNotFound);
}

/// <summary>UC-29 by the seller's app (AF-04, AF-06).</summary>
public class CancelAppSubscriptionCommandHandler(
    AppAccess access,
    SubscriptionChanges changes,
    SubscriptionCancellations cancellations)
    : ICommandHandlerAsync<CancelAppSubscriptionCommand, SubscriptionChangeCommandOutput>
{
    public async Task<DataOutput<SubscriptionChangeCommandOutput?>> HandleAsync(CancelAppSubscriptionCommand command,
        CancellationToken cancellationToken = default)
    {
        var (subscription, errors) = await AppSubscriptions.FindAsync(access, changes, command.IntegrationId,
            command.SubscriptionId, cancellationToken);

        return subscription is null
            ? DataOutput<SubscriptionChangeCommandOutput?>.New.WithErrors(errors)
            : await cancellations.CancelAsync(subscription, command.Timing, cancellationToken);
    }
}

/// <summary>UC-29 step 5 by the seller's app.</summary>
public class UncancelAppSubscriptionCommandHandler(
    AppAccess access,
    SubscriptionChanges changes,
    SubscriptionCancellations cancellations)
    : ICommandHandlerAsync<UncancelAppSubscriptionCommand, SubscriptionChangeCommandOutput>
{
    public async Task<DataOutput<SubscriptionChangeCommandOutput?>> HandleAsync(UncancelAppSubscriptionCommand command,
        CancellationToken cancellationToken = default)
    {
        var (subscription, errors) = await AppSubscriptions.FindAsync(access, changes, command.IntegrationId,
            command.SubscriptionId, cancellationToken);

        return subscription is null
            ? DataOutput<SubscriptionChangeCommandOutput?>.New.WithErrors(errors)
            : await cancellations.UndoAsync(subscription);
    }
}

/// <summary>UC-29 by an Owner or Admin (AF-03, AF-05).</summary>
public class CancelSellerSubscriptionCommandHandler(
    SellerAccess access,
    SubscriptionChanges changes,
    SubscriptionCancellations cancellations,
    SubscriptionHistory history)
    : ICommandHandlerAsync<CancelSellerSubscriptionCommand, SubscriptionChangeCommandOutput>
{
    public async Task<DataOutput<SubscriptionChangeCommandOutput?>> HandleAsync(
        CancelSellerSubscriptionCommand command, CancellationToken cancellationToken = default)
    {
        var (subscription, errors) = await SellerSubscriptions.FindAsync(access, changes, command.SellerId,
            command.ActingIdentityId, command.SubscriptionId, cancellationToken);

        return subscription is null
            ? DataOutput<SubscriptionChangeCommandOutput?>.New.WithErrors(errors)
            : await history.RecordAsync(subscription, command.ActingIdentityId,
                () => cancellations.CancelAsync(subscription, command.Timing, cancellationToken));
    }
}

/// <summary>UC-29 step 5 by an Owner or Admin.</summary>
public class UncancelSellerSubscriptionCommandHandler(
    SellerAccess access,
    SubscriptionChanges changes,
    SubscriptionCancellations cancellations,
    SubscriptionHistory history)
    : ICommandHandlerAsync<UncancelSellerSubscriptionCommand, SubscriptionChangeCommandOutput>
{
    public async Task<DataOutput<SubscriptionChangeCommandOutput?>> HandleAsync(
        UncancelSellerSubscriptionCommand command, CancellationToken cancellationToken = default)
    {
        var (subscription, errors) = await SellerSubscriptions.FindAsync(access, changes, command.SellerId,
            command.ActingIdentityId, command.SubscriptionId, cancellationToken);

        return subscription is null
            ? DataOutput<SubscriptionChangeCommandOutput?>.New.WithErrors(errors)
            : await history.RecordAsync(subscription, command.ActingIdentityId,
                () => cancellations.UndoAsync(subscription));
    }
}

/// <summary>A subscription of the member's seller, when their role may manage subscriptions (AF-05).</summary>
internal static class SellerSubscriptions
{
    public static async Task<(Subscription? Subscription, IReadOnlyList<string> Errors)> FindAsync(
        SellerAccess access, SubscriptionChanges changes, Guid sellerId, Guid identityId, Guid subscriptionId,
        CancellationToken cancellationToken)
    {
        var allowed = await access.CheckAsync(sellerId, identityId, SellerPermission.ManageSubscriptions,
            cancellationToken);

        if (!allowed.Allowed)
        {
            return (null, allowed.Errors);
        }

        var subscription = await changes.FindAsync(x => x.PublicId == subscriptionId && x.Seller.PublicId == sellerId,
            cancellationToken);

        return subscription is null ? (null, [SubscriptionChangeMessages.SubscriptionNotFound]) : (subscription, []);
    }
}
