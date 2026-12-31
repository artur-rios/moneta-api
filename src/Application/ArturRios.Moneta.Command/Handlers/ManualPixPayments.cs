using ArturRios.Data.Relational.Core.Interfaces;
using ArturRios.Mediator.Command.Interfaces;
using ArturRios.Moneta.Command.Input;
using ArturRios.Moneta.Command.Output;
using ArturRios.Moneta.Domain;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Shared.Checkouts;
using ArturRios.Moneta.Shared.Data;
using ArturRios.Moneta.Shared.Messages;
using ArturRios.Moneta.Shared.Payments;
using ArturRios.Moneta.Shared.Sellers;
using ArturRios.Output;
using Microsoft.EntityFrameworkCore;

namespace ArturRios.Moneta.Command.Handlers;

/// <summary>
///     UC-24: a checkout is paid by manual Pix, to the seller's own Pix key, and the payment counts only once an Owner
///     or Admin confirms it by hand (BR-15). No company is called: the customer is shown a BR Code (FR-CK-19), the
///     payment stays Pending until a member confirms or rejects it (FR-CK-20), and the checkout is then completed or
///     failed by the steps a card's is (<see cref="CheckoutPayments" />, FR-CK-22, FR-CK-23).
/// </summary>
public sealed class ManualPixPayments(
    CheckoutPages pages,
    CheckoutPayments checkoutPayments,
    IAsyncRepository<Payment, long> payments,
    IAsyncRepository<Checkout, long> checkouts,
    ITransactions transactions,
    TimeProvider clock)
{
    private static DataOutput<ManualPixPaymentCommandOutput?> New => DataOutput<ManualPixPaymentCommandOutput?>.New;

    /// <summary>
    ///     Step 3, on an Open or Failed checkout with the customer's details: a Pending payment of the total, under a
    ///     reference of its own, and the checkout waiting for it. AF-01: nothing starts when manual Pix is not offered.
    /// </summary>
    public async Task<CardOutcome> StartAsync(Checkout checkout, CancellationToken cancellationToken)
    {
        var methods = await pages.MethodsAsync(checkout, cancellationToken);

        if (!await pages.ManualPixOfferedAsync(checkout, methods, cancellationToken))
        {
            return CardOutcome.Failed(CheckoutPageMessages.ManualPixNotOffered);
        }

        var now = clock.GetUtcNow();
        var existing = await checkoutPayments.FindCustomerAsync(checkout, cancellationToken);
        var customer = existing ?? CheckoutPayments.NewCustomer(checkout, now);
        var bill = Bill.ForCheckout(checkout, customer, now);
        var reference = BrCode.NewReference();
        var payment = Payment.ByManualPix(bill, reference, now);

        return await checkoutPayments.ClaimAsync(checkout, customer, existing is null, bill, payment,
            x => x.AwaitManualPix(payment.IdempotencyKey, reference), cancellationToken)
            ? new CardOutcome(CheckoutPageMessages.ManualPixWaiting, null)
            : CardOutcome.Failed(CheckoutPageMessages.NotPayable);
    }

    /// <summary>
    ///     Steps 6 and 7, AF-02 and AF-06: <paramref name="member" /> confirms or rejects a manual Pix payment of the
    ///     seller. AF-04: one of another seller, or that is no manual Pix payment, is not found. AF-05: one already
    ///     confirmed or rejected is a conflict, and nothing changes.
    /// </summary>
    public async Task<DataOutput<ManualPixPaymentCommandOutput?>> SettleAsync(Guid sellerId, Guid paymentId,
        Guid member, bool confirm, CancellationToken cancellationToken)
    {
        var billId = await payments.Query().AsNoTracking()
            .Where(x => x.PublicId == paymentId && x.Method == PaymentKind.ManualPix &&
                        x.Bill.Seller.PublicId == sellerId)
            .Select(x => (Guid?)x.Bill.PublicId)
            .FirstOrDefaultAsync(cancellationToken);

        if (billId is null)
        {
            return New.WithError(ManualPixPaymentMessages.NotFound);
        }

        // The checkout is read before the payment, and every answer saves both at once, bumping the checkout's stamp.
        // So an answer saved between the two reads shows on the payment, and one saved after both makes this one's
        // save of the checkout fail: of two answers at once, or an answer and the checkout's expiry, one is kept.
        var checkout = await pages.FindAsync(x => x.Bill != null && x.Bill.PublicId == billId, cancellationToken);
        var payment = await payments.Query()
            .Include(x => x.Bill).ThenInclude(x => x.Seller)
            .Include(x => x.Bill).ThenInclude(x => x.Customer)
            .Include(x => x.Refunds)
            .FirstAsync(x => x.PublicId == paymentId, cancellationToken);

        if (payment.State != PaymentState.Pending)
        {
            return New.WithError(ManualPixPaymentMessages.AlreadySettled);
        }

        // The checkout still waits for this payment: it is paid, or fails, as any checkout does.
        if (checkout is { State: CheckoutState.Processing } && checkout.AttemptKey == payment.IdempotencyKey)
        {
            var saved = confirm
                ? (await checkoutPayments.CompleteAsync(checkout, payment, trial: false, null, null, member)).Message ==
                  CheckoutPageMessages.Paid
                : await checkoutPayments.FailAsync(checkout, Payment.RejectedReason, () => Reject(payment, member));

            return saved
                ? Data(payment, checkout, confirm ? ManualPixPaymentMessages.Confirmed : ManualPixPaymentMessages.Rejected)
                : New.WithError(ManualPixPaymentMessages.ChangedMeanwhile);
        }

        // A Pending payment's checkout either waits for it or ended; anything else was read while it changed.
        if (checkout is not { State: CheckoutState.Expired or CheckoutState.Canceled })
        {
            return New.WithError(ManualPixPaymentMessages.ChangedMeanwhile);
        }

        // AF-06 (FR-CK-31): the checkout expired or was canceled, and stays so. A confirmation is recorded, the money
        // owed back outside Moneta; a rejection fails the payment. Nothing starts, and no event names either (§5.9).
        var late = await transactions.RunAsync(async () =>
        {
            var now = clock.GetUtcNow();

            if (confirm)
            {
                payment.ConfirmLate(member, now);
                payment.RecordSettlement(member, now);
            }
            else
            {
                Reject(payment, member);
            }

            return (await payments.UpdateAsync(payment, CancellationToken.None)).Success &&
                   (await checkouts.UpdateAsync(checkout, CancellationToken.None)).Success;
        }, CancellationToken.None);

        return late
            ? Data(payment, checkout, confirm ? ManualPixPaymentMessages.ConfirmedLate : ManualPixPaymentMessages.Rejected)
            : New.WithError(ManualPixPaymentMessages.ChangedMeanwhile);
    }

    private void Reject(Payment payment, Guid member)
    {
        var now = clock.GetUtcNow();

        payment.Reject(member, now);
        payment.RecordSettlement(member, now);
    }

    private static DataOutput<ManualPixPaymentCommandOutput?> Data(Payment payment, Checkout? checkout,
        string message) =>
        New.WithData(new ManualPixPaymentCommandOutput { Payment = ManualPixPaymentView.From(payment, checkout) })
            .WithMessage(message);
}

/// <summary>UC-24 steps 6 and 7 by an Owner or Admin of an active seller (AF-03, AF-07).</summary>
public class ConfirmManualPixPaymentCommandHandler(SellerAccess access, ManualPixPayments manualPix)
    : ICommandHandlerAsync<ConfirmManualPixPaymentCommand, ManualPixPaymentCommandOutput>
{
    public async Task<DataOutput<ManualPixPaymentCommandOutput?>> HandleAsync(ConfirmManualPixPaymentCommand command,
        CancellationToken cancellationToken = default)
    {
        var allowed = await access.CheckAsync(command.SellerId, command.ActingIdentityId,
            SellerPermission.ConfirmManualPixPayments, cancellationToken);

        return allowed.Allowed
            ? await manualPix.SettleAsync(command.SellerId, command.PaymentId, command.ActingIdentityId, true,
                cancellationToken)
            : DataOutput<ManualPixPaymentCommandOutput?>.New.WithErrors(allowed.Errors);
    }
}

/// <summary>UC-24 AF-02 by an Owner or Admin of an active seller (AF-03, AF-07).</summary>
public class RejectManualPixPaymentCommandHandler(SellerAccess access, ManualPixPayments manualPix)
    : ICommandHandlerAsync<RejectManualPixPaymentCommand, ManualPixPaymentCommandOutput>
{
    public async Task<DataOutput<ManualPixPaymentCommandOutput?>> HandleAsync(RejectManualPixPaymentCommand command,
        CancellationToken cancellationToken = default)
    {
        var allowed = await access.CheckAsync(command.SellerId, command.ActingIdentityId,
            SellerPermission.ConfirmManualPixPayments, cancellationToken);

        return allowed.Allowed
            ? await manualPix.SettleAsync(command.SellerId, command.PaymentId, command.ActingIdentityId, false,
                cancellationToken)
            : DataOutput<ManualPixPaymentCommandOutput?>.New.WithErrors(allowed.Errors);
    }
}
