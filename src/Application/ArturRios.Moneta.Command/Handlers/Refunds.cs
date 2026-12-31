using ArturRios.Billing.Gateway;
using ArturRios.Data.Relational.Core.Interfaces;
using ArturRios.Mediator.Command.Interfaces;
using ArturRios.Moneta.Command.Emails;
using ArturRios.Moneta.Command.Input;
using ArturRios.Moneta.Command.Output;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Shared.Apps;
using ArturRios.Moneta.Shared.Data;
using ArturRios.Moneta.Shared.Email;
using ArturRios.Moneta.Shared.Messages;
using ArturRios.Moneta.Shared.Payments;
using ArturRios.Moneta.Shared.Sellers;
using ArturRios.Output;
using Microsoft.EntityFrameworkCore;

namespace ArturRios.Moneta.Command.Handlers;

/// <summary>
///     UC-34: a payment is refunded through the account that took it (FR-RF-04), in full or in part, up to what remains
///     (FR-RF-05), within its company's time limit (FR-RF-06). The refund is written Pending with its idempotency key
///     before the company is asked; the company's answer or events settle it (FR-RF-08). Moneta also refunds on its own,
///     in full, a payment confirmed after its checkout ended (FR-CK-30).
/// </summary>
public sealed class Refunds(
    IAsyncRepository<Payment, long> payments,
    IAsyncRepository<Refund, long> refunds,
    IAsyncRepository<OutgoingEmail, long> emails,
    IEmailOutbox outbox,
    IPaymentGateways gateways,
    IEventRecorder events,
    ITransactions transactions,
    TimeProvider clock)
{
    /// <summary>
    ///     How long an event naming a refund Moneta does not know is sent back for later while a refund of the account
    ///     still awaits its company's answer: the job's second ask gives that refund its company id.
    /// </summary>
    public static readonly TimeSpan UnansweredWindow = TimeSpan.FromMinutes(10);

    private static DataOutput<RefundCommandOutput?> New => DataOutput<RefundCommandOutput?>.New;

    /// <summary>A payment of the seller, with what a refund of it needs (AF-06).</summary>
    public Task<Payment?> SellerPaymentAsync(Guid sellerId, Guid paymentId, CancellationToken cancellationToken) =>
        Loaded().FirstOrDefaultAsync(x => x.PublicId == paymentId && x.Bill.Seller.PublicId == sellerId,
            cancellationToken);

    /// <summary>
    ///     UC-33: a payment of the customer's, not erased (AF-06, FR-AU-12), with its dispute and the subscription it
    ///     paid for.
    /// </summary>
    public Task<Payment?> CustomerPaymentAsync(Guid customerId, Guid paymentId, CancellationToken cancellationToken) =>
        Loaded().Include(x => x.Dispute).Include(x => x.Bill).ThenInclude(x => x.Subscription)
            .FirstOrDefaultAsync(x => x.PublicId == paymentId && x.Bill.Customer.PublicId == customerId &&
                                      x.Bill.Customer.DeletedAt == null, cancellationToken);

    /// <summary>
    ///     Steps 2 to 4: <paramref name="amount" />, or whatever remains, refunded. <paramref name="actor" /> is the member
    ///     asking, recorded in the change history (FR-RP-04); none for Moneta's own refunds.
    /// </summary>
    public async Task<DataOutput<RefundCommandOutput?>> RefundAsync(Payment payment, long? amount, RefundKind kind,
        string requestedBy, Guid? actor, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var remaining = payment.Refundable;

        if (remaining <= 0)
        {
            return New.WithError(RefundMessages.NothingLeft);
        }

        var asked = amount ?? remaining;

        // AF-01.
        if (asked <= 0 || asked > remaining)
        {
            return New.WithError(RefundMessages.AmountInvalid);
        }

        // AF-02 (FR-RF-06).
        if (payment.PastRefundLimit(now))
        {
            return New.WithError(RefundMessages.PastTimeLimit);
        }

        // One at a time: the company's answer to the one still unsettled says what remains.
        if (payment.Refunds.Any(x => x.State == RefundState.Pending))
        {
            return New.WithError(RefundMessages.RefundPending);
        }

        var refund = Refund.Start(payment, asked, kind, requestedBy, now);

        // FR-GW-06: written before the company is asked, so a lost answer is asked again with the same key. A refund
        // of the payment started meanwhile holds the one Pending place (the database's unique index).
        if (!(await refunds.CreateAsync(refund, CancellationToken.None)).Success)
        {
            payment.Refunds.Remove(refund);

            return New.WithError(RefundMessages.RefundPending);
        }

        return await AskAsync(refund, actor, true) switch
        {
            Answer.Succeeded => Data(refund, RefundMessages.Succeeded),
            Answer.Pending => Data(refund, RefundMessages.Processing),
            Answer.Failed => New.WithError(RefundMessages.Failed),
            Answer.Declined => New.WithError(RefundMessages.Declined),
            _ => New.WithError(RefundMessages.CompanyUnavailable)
        };
    }

    /// <summary>
    ///     The refunds whose company's answer was lost, last asked no later than <paramref name="askedBefore" /> and
    ///     made after <paramref name="madeAfter" />, within the company's key lifetime (FR-GW-06).
    /// </summary>
    public async Task<IReadOnlyList<Refund>> UnansweredAsync(DateTimeOffset askedBefore, DateTimeOffset madeAfter,
        int batchSize, CancellationToken cancellationToken) =>
        await Kept().Where(x => x.State == RefundState.Pending && x.CompanyReference == null &&
                                   x.AskedAt <= askedBefore && x.CreatedAt > madeAfter)
            .OrderBy(x => x.AskedAt).Take(batchSize).ToListAsync(cancellationToken);

    /// <summary>Asks the company again for a refund whose answer was lost, with its own key.</summary>
    public Task AskAgainAsync(Refund refund) => AskAsync(refund, null, false);

    /// <summary>
    ///     FR-CK-30: the payments confirmed after their checkout ended, not yet refunded by Moneta. One whose refund the
    ///     company refused is left to the seller, and so is every manual Pix payment, which no company took: Moneta
    ///     never refunds one itself (FR-CK-31, FR-RF-14).
    /// </summary>
    public async Task<IReadOnlyList<Payment>> OwedAsync(int batchSize, CancellationToken cancellationToken) =>
        await Loaded().Where(x => x.RefundDueAt != null && x.State == PaymentState.Succeeded &&
                                  x.Method != PaymentKind.ManualPix &&
                                  !x.Refunds.Any(r => r.Kind == RefundKind.Automatic))
            .OrderBy(x => x.RefundDueAt).Take(batchSize).ToListAsync(cancellationToken);

    /// <summary>
    ///     Step 4, AF-04: the company reports a refund Succeeded or Failed, which may follow its success, when the bank
    ///     returns the money. An event naming a refund Moneta did not make is not handled.
    /// </summary>
    /// <returns>Null for any other kind of event.</returns>
    public async Task<EventApplication?> ApplyAsync(PaymentAccount account, GatewayEvent @event,
        CancellationToken cancellationToken)
    {
        if (@event.Type is not (GatewayEventTypes.RefundSucceeded or GatewayEventTypes.RefundFailed))
        {
            return null;
        }

        var accountId = account.Id;
        var refund = await Kept().FirstOrDefaultAsync(x => x.Payment.PaymentAccount!.Id == accountId &&
                                                              x.CompanyReference == @event.ObjectId,
            cancellationToken);

        if (refund is null)
        {
            var since = clock.GetUtcNow() - UnansweredWindow;

            return await refunds.Query().AnyAsync(x => x.Payment.PaymentAccount!.Id == accountId &&
                                                       x.State == RefundState.Pending &&
                                                       x.CompanyReference == null && x.AskedAt > since,
                cancellationToken)
                ? EventApplication.Later
                : EventApplication.Unhandled;
        }

        var now = clock.GetUtcNow();
        var changed = @event.Type == GatewayEventTypes.RefundSucceeded ? refund.Succeed(now) : refund.Fail(now);

        return !changed || await SaveAsync(refund) ? EventApplication.Applied : EventApplication.Later;
    }

    private IQueryable<Payment> Loaded() => payments.Query()
        .Include(x => x.Bill).ThenInclude(x => x.Customer)
        .Include(x => x.Bill).ThenInclude(x => x.Seller)
        .Include(x => x.PaymentAccount)
        .Include(x => x.Refunds);

    private IQueryable<Refund> Kept() => refunds.Query()
        .Include(x => x.Payment).ThenInclude(x => x.Bill).ThenInclude(x => x.Customer)
        .Include(x => x.Payment).ThenInclude(x => x.Bill).ThenInclude(x => x.Seller)
        .Include(x => x.Payment).ThenInclude(x => x.PaymentAccount);

    /// <summary>Step 3: the company is asked, with the refund's own key, and its answer applied.</summary>
    private async Task<Answer> AskAsync(Refund refund, Guid? actor, bool first)
    {
        var payment = refund.Payment;
        var now = clock.GetUtcNow();
        refund.Asked(now);
        var result = payment.PaymentAccount is { } account && payment.CompanyReference is { } paymentId &&
                     gateways.Gateway(account) is { } gateway
            ? await gateway.RefundAsync(new RefundRequest
            {
                PaymentId = paymentId,
                Amount = new Money(refund.Amount, payment.Bill.Currency),
                IdempotencyKey = refund.IdempotencyKey.ToString()
            }, CancellationToken.None)
            : GatewayResult<GatewayRefund>.Unavailable("No gateway for the payment's account.", false);

        Answer answer;

        switch (result.Outcome)
        {
            case GatewayOutcomes.Succeeded:
                refund.Reference(result.Value!.RefundId);
                answer = result.Value.State switch
                {
                    GatewayRefundStates.Succeeded => refund.Succeed(now) ? Answer.Succeeded : Answer.Pending,
                    GatewayRefundStates.Failed => refund.Fail(now) ? Answer.Failed : Answer.Pending,
                    _ => Answer.Pending
                };
                break;

            case GatewayOutcomes.Declined:
                refund.Fail(now);
                answer = Answer.Declined;
                break;

            // The company may have refunded it: asked again with the same key (FR-GW-06).
            case GatewayOutcomes.Unavailable when result.OutcomeUnknown:
                answer = Answer.Pending;
                break;

            // AF-03: it did not act, so a new refund is dropped and nothing was refunded. Asked again, the first ask
            // may still have acted: it stays Pending.
            default:
                if (first)
                {
                    await DropAsync(refund);
                }
                else
                {
                    await refunds.UpdateAsync(refund, CancellationToken.None);
                }

                return Answer.Unavailable;
        }

        if (actor is { } member)
        {
            refund.Record(member, now);
        }

        await SaveAsync(refund);

        return answer;
    }

    /// <summary>
    ///     AF-03: deleted, and only then taken out of its payment's refunds. Taken out first, a refund the context
    ///     tracks is a required relationship severed, which Entity Framework refuses as soon as it detects changes, as
    ///     the repository does before it marks the refund deleted: the delete failed and the refund stayed Pending.
    /// </summary>
    private async Task DropAsync(Refund refund)
    {
        await refunds.DeleteAsync(refund, CancellationToken.None);
        refund.Payment.Refunds.Remove(refund);
    }

    /// <summary>The refund saved with its app event, and on success its email to the customer (FR-EV-05, FR-EM-09).</summary>
    private async Task<bool> SaveAsync(Refund refund)
    {
        var settled = refund.SettledAt is not null;
        var succeeded = refund.State == RefundState.Succeeded;
        var customer = refund.Payment.Bill.Customer;
        var email = settled && succeeded && customer.Email is not null
            ? outbox.Queue(RefundEmails.Succeeded(refund))
            : null;

        var saved = await transactions.RunAsync(async () =>
        {
            if (settled)
            {
                await events.RecordAsync(refund.Payment.Bill.Seller,
                    succeeded ? EventTypes.RefundSucceeded : EventTypes.RefundFailed, AppRefundView.From(refund),
                    CancellationToken.None);
            }

            return (email is null || (await emails.CreateAsync(email, CancellationToken.None)).Success) &&
                   (await refunds.UpdateAsync(refund, CancellationToken.None)).Success;
        }, CancellationToken.None);

        if (saved && email is not null)
        {
            await outbox.TrySendAsync(email, CancellationToken.None);
        }

        return saved;
    }

    private static DataOutput<RefundCommandOutput?> Data(Refund refund, string message) =>
        New.WithData(new RefundCommandOutput { Refund = AppRefundView.From(refund) }).WithMessage(message);

    private enum Answer
    {
        Succeeded,
        Pending,
        Failed,
        Declined,
        Unavailable
    }
}

/// <summary>UC-34 steps 1 to 4 by an Owner or Admin (AF-05, AF-06).</summary>
public class RefundPaymentCommandHandler(SellerAccess access, Refunds refunds)
    : ICommandHandlerAsync<RefundPaymentCommand, RefundCommandOutput>
{
    public async Task<DataOutput<RefundCommandOutput?>> HandleAsync(RefundPaymentCommand command,
        CancellationToken cancellationToken = default)
    {
        var allowed = await access.CheckAsync(command.SellerId, command.ActingIdentityId,
            SellerPermission.RefundPayments, cancellationToken);

        if (!allowed.Allowed)
        {
            return DataOutput<RefundCommandOutput?>.New.WithErrors(allowed.Errors);
        }

        return await refunds.SellerPaymentAsync(command.SellerId, command.PaymentId, cancellationToken) is { } payment
            ? await refunds.RefundAsync(payment, command.Amount, RefundKind.Seller,
                command.ActingIdentityId.ToString(), command.ActingIdentityId, cancellationToken)
            : DataOutput<RefundCommandOutput?>.New.WithError(RefundMessages.PaymentNotFound);
    }
}
