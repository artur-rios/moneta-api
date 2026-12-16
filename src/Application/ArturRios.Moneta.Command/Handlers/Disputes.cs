using ArturRios.Billing.Gateway;
using ArturRios.Data.Relational.Core.Interfaces;
using ArturRios.Moneta.Command.Emails;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Shared.Apps;
using ArturRios.Moneta.Shared.Data;
using ArturRios.Moneta.Shared.Email;
using ArturRios.Moneta.Shared.Payments;
using Microsoft.EntityFrameworkCore;

namespace ArturRios.Moneta.Command.Handlers;

/// <summary>
///     UC-35: a company's dispute on a payment its account took is recorded under the company's dispute id
///     (FR-RF-09), the seller's Owners and Admins emailed and its apps told (FR-RF-10); its outcome marks it Won or
///     Lost (FR-RF-11), and a lost one suspends the subscription the payment paid for (FR-RF-12).
/// </summary>
public sealed class Disputes(
    IAsyncRepository<Payment, long> payments,
    IAsyncRepository<Dispute, long> disputes,
    IAsyncRepository<Subscription, long> subscriptions,
    IAsyncRepository<Member, long> members,
    IAsyncRepository<OutgoingEmail, long> emails,
    IEmailOutbox outbox,
    IEventRecorder events,
    ITransactions transactions,
    TimeProvider clock)
{
    /// <summary>
    ///     Steps 2 to 7. A dispute opened or updated is recorded once; its outcome closes it, recording it first when
    ///     its opening never arrived (AF-04). A payment the account did not take is not handled (AF-03).
    /// </summary>
    /// <returns>Null for any other kind of event.</returns>
    public async Task<EventApplication?> ApplyAsync(PaymentAccount account, GatewayEvent @event,
        CancellationToken cancellationToken)
    {
        if (@event.Type is not (GatewayEventTypes.DisputeOpened or GatewayEventTypes.DisputeUpdated
            or GatewayEventTypes.DisputeClosed))
        {
            return null;
        }

        var accountId = account.Id;
        var payment = await payments.Query()
            .Include(x => x.Bill).ThenInclude(x => x.Seller)
            .Include(x => x.Bill).ThenInclude(x => x.Customer)
            .Include(x => x.Bill).ThenInclude(x => x.Subscription).ThenInclude(x => x!.Customer)
            .Include(x => x.Bill).ThenInclude(x => x.Subscription).ThenInclude(x => x!.Price)
            .Include(x => x.Bill).ThenInclude(x => x.Subscription).ThenInclude(x => x!.Coupon)
            .Include(x => x.Bill).ThenInclude(x => x.Subscription).ThenInclude(x => x!.ScheduledPrice)
            .Include(x => x.PaymentAccount)
            .Include(x => x.Dispute)
            .FirstOrDefaultAsync(x => x.PaymentAccount!.Id == accountId && x.CompanyReference == @event.ObjectId,
                cancellationToken);

        if (payment is null)
        {
            return EventApplication.Unhandled;
        }

        var now = clock.GetUtcNow();

        if (@event.Type != GatewayEventTypes.DisputeClosed)
        {
            return payment.Dispute is not null || await OpenAsync(payment, @event.DisputeId!, now, cancellationToken)
                ? EventApplication.Applied
                : EventApplication.Later;
        }

        var dispute = payment.Dispute;
        var recorded = dispute is not null;
        dispute ??= Dispute.Open(payment, @event.DisputeId!, now);

        if (!dispute.Close(@event.DisputeOutcome == GatewayDisputeOutcomes.Won, now))
        {
            return EventApplication.Applied;
        }

        return await CloseAsync(dispute, recorded) ? EventApplication.Applied : EventApplication.Later;
    }

    /// <summary>Steps 3 and 4: recorded Open, with its email to each Owner and Admin and its app event.</summary>
    private async Task<bool> OpenAsync(Payment payment, string disputeId, DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var dispute = Dispute.Open(payment, disputeId, now);
        var sellerId = payment.Bill.Seller.Id;
        var addresses = await members.Query()
            .Where(x => x.Seller.Id == sellerId && x.Role != MemberRole.Viewer)
            .Select(x => x.Email).ToListAsync(cancellationToken);
        var queued = addresses.Select(to => outbox.Queue(DisputeEmails.Opened(dispute, to))).ToList();

        var saved = await transactions.RunAsync(async () =>
        {
            await events.RecordAsync(payment.Bill.Seller, EventTypes.DisputeOpened, AppDisputeView.From(dispute),
                CancellationToken.None);

            foreach (var email in queued)
            {
                if (!(await emails.CreateAsync(email, CancellationToken.None)).Success)
                {
                    return false;
                }
            }

            return (await disputes.CreateAsync(dispute, CancellationToken.None)).Success;
        }, CancellationToken.None);

        if (!saved)
        {
            return false;
        }

        foreach (var email in queued)
        {
            await outbox.TrySendAsync(email, CancellationToken.None);
        }

        return true;
    }

    /// <summary>
    ///     Steps 6 and 7, AF-05: closed with its app event; lost, the subscription the payment paid for is suspended for
    ///     the seller's suspension period, unless it already ended or is suspended.
    /// </summary>
    private async Task<bool> CloseAsync(Dispute dispute, bool recorded)
    {
        var payment = dispute.Payment;
        var seller = payment.Bill.Seller;
        var subscription = dispute.State == DisputeState.Lost &&
                           payment.Bill.Subscription is
                           { State: SubscriptionState.Trialing or SubscriptionState.Active or SubscriptionState.PastDue } owed
            ? owed
            : null;

        subscription?.Suspend(dispute.ClosedAt!.Value, seller.SuspensionDays);

        return await transactions.RunAsync(async () =>
        {
            await events.RecordAsync(seller, EventTypes.DisputeClosed, AppDisputeView.From(dispute),
                CancellationToken.None);

            if (subscription is not null)
            {
                await events.RecordAsync(seller, EventTypes.SubscriptionSuspended,
                    AppSubscriptionView.From(subscription), CancellationToken.None);

                if (!(await subscriptions.UpdateAsync(subscription, CancellationToken.None)).Success)
                {
                    return false;
                }
            }

            return recorded
                ? (await disputes.UpdateAsync(dispute, CancellationToken.None)).Success
                : (await disputes.CreateAsync(dispute, CancellationToken.None)).Success;
        }, CancellationToken.None);
    }
}
