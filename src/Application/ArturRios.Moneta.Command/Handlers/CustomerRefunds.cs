using ArturRios.Data.Relational.Core.Interfaces;
using ArturRios.Mediator.Command.Interfaces;
using ArturRios.Moneta.Command.Input;
using ArturRios.Moneta.Command.Output;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Shared.Messages;
using ArturRios.Output;
using Microsoft.EntityFrameworkCore;

namespace ArturRios.Moneta.Command.Handlers;

/// <summary>
///     UC-33 (FR-RF-01 – FR-RF-04): within 7 days of a payment, the customer has it refunded in full, automatically,
///     through the account that took it, and the subscription it paid for is canceled at once. The refund settles like
///     any other (FR-RF-08): its success emails the customer, its failure creates <c>refund.failed</c> (AF-04).
/// </summary>
public class RequestCustomerRefundCommandHandler(
    Refunds refunds,
    SubscriptionChanges changes,
    Renewals renewals,
    IAsyncRepository<Payment, long> payments,
    TimeProvider clock)
    : ICommandHandlerAsync<RequestCustomerRefundCommand, RefundCommandOutput>
{
    private static DataOutput<RefundCommandOutput?> New => DataOutput<RefundCommandOutput?>.New;

    public async Task<DataOutput<RefundCommandOutput?>> HandleAsync(RequestCustomerRefundCommand command,
        CancellationToken cancellationToken = default)
    {
        if (await refunds.CustomerPaymentAsync(command.CustomerId, command.PaymentId, cancellationToken) is not
            { } payment)
        {
            return New.WithError(CustomerRefundMessages.PaymentNotFound);
        }

        switch (payment.CustomerRefund(clock.GetUtcNow()))
        {
            case CustomerRefundOption.AskSeller:
                return New.WithError(CustomerRefundMessages.AskSeller);

            // AF-02, AF-03.
            case null when payment.Dispute is not null:
                return New.WithError(CustomerRefundMessages.Disputed);
            case null when payment.Refunds.Any(x => x.State != RefundState.Failed):
                return New.WithError(CustomerRefundMessages.AlreadyRefunded);
            case null:
                return New.WithError(RefundMessages.NothingLeft);
        }

        // Step 4 must follow the refund: a payment of the subscription still being confirmed may have taken money
        // that ending it now would leave behind (FR-GW-16), so the refund waits with it.
        var subscription = payment.Bill.Subscription is { State: not SubscriptionState.Canceled } owned
            ? await changes.FindAsync(x => x.Id == owned.Id, cancellationToken)
            : null;

        if (subscription is not null && await SettlingAsync(subscription.Id, cancellationToken))
        {
            return New.WithError(SubscriptionChangeMessages.PaymentSettling);
        }

        // Step 3.
        var refunded = await refunds.RefundAsync(payment, null, RefundKind.Automatic, Refund.ByCustomer, null,
            cancellationToken);

        // Step 4 (FR-RF-03), whether the company confirmed the refund or will.
        if (refunded.Success && subscription is not null)
        {
            await renewals.CancelNowAsync(subscription, CancellationToken.None);
        }

        return refunded;
    }

    private Task<bool> SettlingAsync(long subscriptionId, CancellationToken cancellationToken) =>
        payments.Query().AnyAsync(x => x.Bill.Subscription!.Id == subscriptionId && x.Bill.State == BillState.Open &&
                                       x.State == PaymentState.Pending, cancellationToken);
}
