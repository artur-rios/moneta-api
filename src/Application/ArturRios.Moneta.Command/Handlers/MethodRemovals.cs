using ArturRios.Billing.Gateway;
using ArturRios.Data.Relational.Core.Interfaces;
using ArturRios.Mediator.Command.Interfaces;
using ArturRios.Moneta.Command.Input;
using ArturRios.Moneta.Command.Output;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Shared.Checkouts;
using ArturRios.Moneta.Shared.Customers;
using ArturRios.Moneta.Shared.Data;
using ArturRios.Moneta.Shared.Messages;
using ArturRios.Moneta.Shared.Payments;
using ArturRios.Output;
using Microsoft.EntityFrameworkCore;

namespace ArturRios.Moneta.Command.Handlers;

/// <summary>
///     UC-32: a customer removes a saved method, and Moneta stops charging it at once, then removes it at its company
///     (FR-PM-07), again later while the company cannot be reached (AF-02); or the company reports it removed, and it is
///     marked unusable (AF-01, FR-PM-09). Either way, its subscriptions move to their backup, or are left with no method
///     and their bills emailed to be paid (FR-PA-12). Pix Automático mandates come in a later release (FR-PM-08).
/// </summary>
public sealed class MethodRemovals(
    IAsyncRepository<PaymentMethod, long> methods,
    IAsyncRepository<Subscription, long> subscriptions,
    IPaymentGateways gateways,
    ITransactions transactions,
    TimeProvider clock)
{
    /// <summary>The customer's saved method <paramref name="methodId" />, not yet removed (AF-03).</summary>
    public Task<PaymentMethod?> MethodAsync(Guid customerId, Guid methodId, CancellationToken cancellationToken) =>
        methods.Query().Include(x => x.PaymentAccount)
            .FirstOrDefaultAsync(x => x.PublicId == methodId && x.Customer.PublicId == customerId &&
                                      x.Customer.DeletedAt == null && x.State != SavedMethodState.Removed,
                cancellationToken);

    /// <summary>Steps 1 to 3: removed in Moneta with its subscriptions moved, then at its company.</summary>
    public async Task<DataOutput<RemovedMethodCommandOutput?>> RemoveAsync(PaymentMethod method,
        CancellationToken cancellationToken)
    {
        var output = DataOutput<RemovedMethodCommandOutput?>.New;
        var users = await UsersAsync(method, cancellationToken);
        method.Remove(clock.GetUtcNow());

        if (!await DropAsync(method, users))
        {
            return output.WithError(PaymentMethodMessages.RemovalFailed);
        }

        await RemoveAtCompanyAsync(method);

        return output.WithData(new RemovedMethodCommandOutput { Method = CustomerMethodView.From(method) })
            .WithMessage(PaymentMethodMessages.MethodRemoved);
    }

    /// <summary>
    ///     Step 2: asks its company to remove it. Removed, or no longer held there, it is done; otherwise it waits for
    ///     <see cref="Jobs.RemoveSavedMethodsJob" /> (AF-02).
    /// </summary>
    /// <returns>Whether the company removed it.</returns>
    public async Task<bool> RemoveAtCompanyAsync(PaymentMethod method)
    {
        var removed = gateways.Gateway(method.PaymentAccount) is { } gateway &&
                      (await gateway.RemoveSavedMethodAsync(method.Token, CancellationToken.None)).Outcome ==
                      GatewayOutcomes.Succeeded;

        if (removed)
        {
            method.RemovedAtCompany();
        }
        else
        {
            method.RemovalTried(clock.GetUtcNow());
        }

        await methods.UpdateAsync(method, CancellationToken.None);

        return removed;
    }

    /// <summary>AF-02: the removals still due at the companies, last tried no later than <paramref name="triedBefore" />.</summary>
    public async Task<IReadOnlyList<PaymentMethod>> DueAsync(DateTimeOffset triedBefore, int batchSize,
        CancellationToken cancellationToken) =>
        await methods.Query().Include(x => x.PaymentAccount)
            .Where(x => x.RemovalDue && (x.RemovalTriedAt == null || x.RemovalTriedAt <= triedBefore))
            .OrderBy(x => x.RemovalTriedAt).Take(batchSize).ToListAsync(cancellationToken);

    /// <summary>
    ///     AF-01: the company reports a saved card removed. A usable one becomes unusable and its subscriptions move; one
    ///     the customer removed while the company could not be reached is no longer due there.
    /// </summary>
    /// <returns>Null when no method of the account has the event's token, or the event is another kind.</returns>
    public async Task<EventApplication?> ApplyAsync(PaymentAccount account, GatewayEvent @event,
        CancellationToken cancellationToken)
    {
        if (@event.Type != GatewayEventTypes.MethodRemoved)
        {
            return null;
        }

        var accountId = account.Id;

        if (await methods.Query().Include(x => x.PaymentAccount)
                .FirstOrDefaultAsync(x => x.PaymentAccount.Id == accountId && x.Token == @event.ObjectId,
                    cancellationToken) is not { } method)
        {
            return null;
        }

        switch (method.State)
        {
            case SavedMethodState.Removed:
                if (method.RemovalDue)
                {
                    method.RemovedAtCompany();
                    await methods.UpdateAsync(method, CancellationToken.None);
                }

                return EventApplication.Applied;
            case SavedMethodState.Unusable:
                return EventApplication.Applied;
        }

        return await MarkUnusableAsync(method, cancellationToken);
    }

    /// <summary>
    ///     AF-01 (FR-PM-09): the company no longer charges a usable method. It becomes unusable and its subscriptions
    ///     move, as step 3 moves them; also when the company no longer holds a card it reports updated (UC-31 AF-11).
    /// </summary>
    /// <returns>Applied, or Later when the change could not be saved.</returns>
    public async Task<EventApplication> MarkUnusableAsync(PaymentMethod method, CancellationToken cancellationToken)
    {
        var users = await UsersAsync(method, cancellationToken);
        method.MarkUnusable();

        return await DropAsync(method, users) ? EventApplication.Applied : EventApplication.Later;
    }

    /// <summary>The subscriptions charging <paramref name="method" /> first or second, with both their methods.</summary>
    private async Task<List<Subscription>> UsersAsync(PaymentMethod method, CancellationToken cancellationToken)
    {
        var id = method.Id;

        return await subscriptions.Query()
            .Include(x => x.DefaultMethod).ThenInclude(x => x!.PaymentAccount)
            .Include(x => x.BackupMethod).ThenInclude(x => x!.PaymentAccount)
            .Where(x => x.DefaultMethodId == id || x.BackupMethodId == id).ToListAsync(cancellationToken);
    }

    /// <summary>Step 3 (FR-PA-12): saves the method's new state and moves its subscriptions, together.</summary>
    private Task<bool> DropAsync(PaymentMethod method, List<Subscription> users) =>
        transactions.RunAsync(async () =>
        {
            if (!(await methods.UpdateAsync(method, CancellationToken.None)).Success)
            {
                return false;
            }

            foreach (var subscription in users)
            {
                subscription.DropMethod(method);

                if (!(await subscriptions.UpdateAsync(subscription, CancellationToken.None)).Success)
                {
                    return false;
                }
            }

            return true;
        }, CancellationToken.None);
}

/// <summary>UC-32 steps 1 to 3.</summary>
public class RemovePaymentMethodCommandHandler(MethodRemovals removals)
    : ICommandHandlerAsync<RemovePaymentMethodCommand, RemovedMethodCommandOutput>
{
    public async Task<DataOutput<RemovedMethodCommandOutput?>> HandleAsync(RemovePaymentMethodCommand command,
        CancellationToken cancellationToken = default) =>
        await removals.MethodAsync(command.CustomerId, command.MethodId, cancellationToken) is { } method
            ? await removals.RemoveAsync(method, cancellationToken)
            : DataOutput<RemovedMethodCommandOutput?>.New.WithError(PaymentMethodMessages.MethodNotFound);
}
