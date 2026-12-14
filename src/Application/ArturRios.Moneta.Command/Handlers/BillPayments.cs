using System.Linq.Expressions;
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
///     UC-30: the customer pays an overdue bill by card, as at a checkout (UC-20): a card typed into the company's
///     fields on the bill's page, or, in their own session, a saved card. The bill is paid, and its subscription Active
///     again, by the renewals' own settling (FR-SB-18, FR-SB-19); a payment of the customer's own never charges the
///     subscription's methods after it. Pix and PayPal come with UC-21 and UC-23.
/// </summary>
public sealed class BillPayments(
    Renewals renewals,
    IAsyncRepository<Bill, long> bills,
    IAsyncRepository<Payment, long> payments,
    IAsyncReadOnlyRepository<PaymentMethod, long> methods,
    IAsyncReadOnlyRepository<PaymentOrderEntry, long> orders,
    IPaymentGateways gateways,
    ITransactions transactions,
    TimeProvider clock)
{
    private static DataOutput<BillPageCommandOutput?> New => DataOutput<BillPageCommandOutput?>.New;

    /// <summary>The bill <paramref name="where" /> matches, with what paying and showing it needs.</summary>
    public Task<Bill?> FindAsync(Expression<Func<Bill, bool>> where, CancellationToken cancellationToken) =>
        renewals.ReadBills().FirstOrDefaultAsync(where, cancellationToken);

    /// <summary>Why the bill cannot be paid now, if it cannot; a bank step the customer left is given up first.</summary>
    public async Task<string?> RefusalAsync(Bill bill, CancellationToken cancellationToken)
    {
        if (bill.Seller.State == SellerState.Suspended)
        {
            return BillPaymentMessages.SellerCannotTakePayments;
        }

        if (Closed(bill) is { } closed)
        {
            return closed;
        }

        var billId = bill.Id;
        var pending = await payments.Query().Where(x => x.Bill.Id == billId && x.State == PaymentState.Pending)
            .ToListAsync(cancellationToken);

        foreach (var payment in pending)
        {
            // The customer starts again: their bank step, if it still waits, is given up (FR-GW-16 holds the rest).
            if (!bill.AtBankStep(payment) || bill.PayAccount is not { } account ||
                gateways.CardGateway(account) is not { } gateway)
            {
                return BillPaymentMessages.PaymentSettling;
            }

            var read = await gateway.GetCardConfirmationAsync(bill.PayConfirmationId!, CancellationToken.None);

            if (read is { Outcome: GatewayOutcomes.NeedsCustomer })
            {
                await renewals.DeclineAsync(payment, PaymentFailureKind.Decline, Payment.AbandonedReason,
                    read.Value?.Payment?.PaymentId);
                continue;
            }

            await SettleAsync(bill, payment, read, reading: true);

            return Closed(bill) ?? BillPaymentMessages.PaymentSettling;
        }

        return null;
    }

    private static string? Closed(Bill bill) => bill.State switch
    {
        BillState.Paid => BillPaymentMessages.AlreadyPaid,
        BillState.Void => BillPaymentMessages.NoLongerPayable,
        _ when !bill.PayableByCustomer => BillPaymentMessages.NotOverdue,
        _ => null
    };

    /// <summary>Step 2: the card fields of the first account of the seller's order that has not failed this bill.</summary>
    public async Task<DataOutput<BillPageCommandOutput?>> PrepareCardEntryAsync(Bill bill,
        CancellationToken cancellationToken)
    {
        var sellerId = bill.Seller.Id;
        var currency = bill.Currency;
        var accounts = await orders.Query()
            .Where(x => x.SellerId == sellerId && x.Currency == currency && x.Method == PaymentMethodKind.Card &&
                        x.PaymentAccount.State == PaymentAccountState.Active)
            .OrderBy(x => x.Position).Select(x => x.PaymentAccount).ToListAsync(cancellationToken);

        if (accounts.Count == 0)
        {
            return New.WithError(BillPaymentMessages.CardNotOffered);
        }

        var amount = new Money(bill.Total, bill.Currency);

        // AF-04: one that cannot show its fields now fails the bill too, and the next is tried.
        foreach (var account in accounts.Where(x => !bill.PayFailedAt(x)))
        {
            var entry = gateways.CardGateway(account) is { } gateway
                ? await gateway.PrepareCardEntryAsync(new CardEntryRequest
                {
                    Amount = amount,
                    Mode = CardEntryModes.Pay,
                    Reference = bill.PublicId.ToString(),
                    CustomerToken = await CustomerTokenAsync(bill, account, cancellationToken)
                }, cancellationToken)
                : null;

            if (entry?.Outcome != GatewayOutcomes.Succeeded)
            {
                bill.PayAccountFailed(account);
                continue;
            }

            bill.StartPayAttempt(account, Guid.NewGuid());
            await bills.UpdateAsync(bill, CancellationToken.None);

            return Answer(bill, BillPaymentMessages.CardEntryReady, cardEntry: new CardEntryView(entry.Value!.Company,
                entry.Value.ClientKey, entry.Value.ClientData, CardEntryModes.Pay.ToString(), amount.Amount,
                amount.CurrencyCode));
        }

        await bills.UpdateAsync(bill, CancellationToken.None);

        return New.WithError(BillPaymentMessages.CardUnavailable);
    }

    /// <summary>Steps 3 and 4: pays with the card the fields gave, at the attempt's account.</summary>
    public async Task<DataOutput<BillPageCommandOutput?>> PayWithCardAsync(Bill bill, string? entryToken)
    {
        if (bill is not { PayAttemptKey: { } key, PayAccount: { } account })
        {
            return New.WithError(BillPaymentMessages.CardEntryMissing);
        }

        if (string.IsNullOrWhiteSpace(entryToken))
        {
            return New.WithError(BillPaymentMessages.EntryTokenRequired);
        }

        // AF-04: the account cannot be used now; the card fields are loaded from the next one.
        if (gateways.CardGateway(account) is not { } gateway)
        {
            bill.PayAccountFailed(account);
            bill.ReleasePayAttempt();
            await bills.UpdateAsync(bill, CancellationToken.None);

            return New.WithError(BillPaymentMessages.CardAccountFailed);
        }

        var payment = Payment.ByCustomer(bill, account, key, clock.GetUtcNow());

        // Of two payments at once, one is created and the other refused (one pending payment of the customer's own).
        if (!await transactions.RunAsync(async () => (await payments.CreateAsync(payment, CancellationToken.None)).Success,
                CancellationToken.None))
        {
            return New.WithError(BillPaymentMessages.PaymentSettling);
        }

        // From here the company may act: the attempt is seen through even if the customer leaves.
        var result = await gateway.ConfirmCardAsync(new CardConfirmationRequest
        {
            EntryToken = entryToken,
            Amount = new Money(bill.Total, bill.Currency),
            Mode = CardEntryModes.Pay,
            Reference = payment.PublicId.ToString(),
            IdempotencyKey = key.ToString(),
            CustomerToken = await CustomerTokenAsync(bill, account, CancellationToken.None)
        }, CancellationToken.None);

        return await SettleAsync(bill, payment, result, reading: false);
    }

    /// <summary>The customer is back from their bank's step: the confirmation is read back (FR-GW-17).</summary>
    public async Task<DataOutput<BillPageCommandOutput?>> RefreshAsync(Bill bill, CancellationToken cancellationToken)
    {
        var key = bill.PayAttemptKey;
        var payment = key is null
            ? null
            : await payments.Query().FirstOrDefaultAsync(x => x.IdempotencyKey == key, cancellationToken);

        if (payment is not { State: PaymentState.Pending } || bill.PayConfirmationId is not { } confirmationId ||
            bill.PayAccount is not { } account || gateways.CardGateway(account) is not { } gateway)
        {
            return Answer(bill, bill.State == BillState.Paid ? BillPaymentMessages.Paid
                : payment is { State: PaymentState.Pending } ? BillPaymentMessages.Processing
                : BillPaymentMessages.Retrieved);
        }

        return await SettleAsync(bill, payment, await gateway.GetCardConfirmationAsync(confirmationId,
            CancellationToken.None), reading: true);
    }

    /// <summary>Steps 3 and 4 in the customer's session: one of their saved cards is charged.</summary>
    public async Task<DataOutput<BillPageCommandOutput?>> PayWithMethodAsync(Bill bill, PaymentMethod method)
    {
        var payment = Payment.ByCustomer(bill, method, clock.GetUtcNow());

        if (!await transactions.RunAsync(async () => (await payments.CreateAsync(payment, CancellationToken.None)).Success,
                CancellationToken.None))
        {
            return New.WithError(BillPaymentMessages.PaymentSettling);
        }

        if (gateways.Gateway(method.PaymentAccount) is not { } gateway)
        {
            await renewals.DeclineAsync(payment, PaymentFailureKind.CompanyFailure, null, null);

            return New.WithError(BillPaymentMessages.CardUnavailable);
        }

        // From here the company may act.
        var result = await gateway.ChargeSavedMethodAsync(new SavedMethodCharge
        {
            MethodToken = method.Token,
            CustomerToken = method.CompanyCustomerToken,
            Amount = new Money(bill.Total, bill.Currency),
            Reference = payment.PublicId.ToString(),
            IdempotencyKey = payment.IdempotencyKey.ToString()
        }, CancellationToken.None);

        switch (result.Outcome)
        {
            case GatewayOutcomes.Succeeded when result.Value!.State == GatewayPaymentStates.Succeeded:
                await renewals.PaidAsync(bill, payment, result.Value.PaymentId);

                return Answer(bill, BillPaymentMessages.Paid);

            case GatewayOutcomes.Succeeded when result.Value!.State == GatewayPaymentStates.Pending:
                payment.Reference(result.Value.PaymentId);
                await payments.UpdateAsync(payment, CancellationToken.None);

                return Answer(bill, BillPaymentMessages.Processing);

            // The issuer asks for a step a saved card's charge cannot take: the customer types the card instead.
            case GatewayOutcomes.NeedsCustomer:
                await renewals.DeclineAsync(payment, PaymentFailureKind.Decline, Renewals.NeedsCustomerReason,
                    result.Value?.PaymentId);

                return New.WithError(BillPaymentMessages.SavedCardNeedsDetails);

            case GatewayOutcomes.Succeeded or GatewayOutcomes.Declined:
                await renewals.DeclineAsync(payment, PaymentFailureKind.Decline, result.Code,
                    result.Value?.PaymentId);

                return New.WithError(result.Code == GatewayErrorCodes.CardCurrencyMismatch
                    ? BillPaymentMessages.CardCurrencyMismatch
                    : BillPaymentMessages.Declined);

            // The company may have charged it; the settle job learns which (FR-GW-16).
            case GatewayOutcomes.Unavailable when result.OutcomeUnknown:
                return Answer(bill, BillPaymentMessages.Processing);

            default:
                await renewals.DeclineAsync(payment, PaymentFailureKind.CompanyFailure, result.Code, null);

                return New.WithError(BillPaymentMessages.CardUnavailable);
        }
    }

    /// <summary>A card confirmation's answer, as the checkout settles one (UC-20 steps 7 to 13).</summary>
    private async Task<DataOutput<BillPageCommandOutput?>> SettleAsync(Bill bill, Payment payment,
        GatewayResult<CardConfirmation> result, bool reading)
    {
        switch (result.Outcome)
        {
            case GatewayOutcomes.Succeeded when result.Value!.Payment is
            { State: GatewayPaymentStates.Failed or GatewayPaymentStates.Canceled } failed:
                return await DeclineAsync(bill, payment, null, failed.PaymentId);

            // Settled later from the company's notification, or read back by its confirmation (FR-GW-17).
            case GatewayOutcomes.Succeeded when result.Value!.Payment is { State: GatewayPaymentStates.Pending }:
                payment.Reference(result.Value.Payment.PaymentId);
                bill.AwaitPayConfirmation(result.Value.ConfirmationId);
                await SaveAsync(bill, payment);

                return Answer(bill, BillPaymentMessages.Processing);

            case GatewayOutcomes.Succeeded:
                await renewals.PaidAsync(bill, payment, result.Value!.Payment?.PaymentId);

                return Answer(bill, BillPaymentMessages.Paid);

            case GatewayOutcomes.NeedsCustomer:
                payment.Reference(result.Value?.Payment?.PaymentId);
                bill.AwaitPayConfirmation(result.Value?.ConfirmationId ?? bill.PayConfirmationId!);
                await SaveAsync(bill, payment);

                return Answer(bill, BillPaymentMessages.NeedsCustomer, customerAction: result.CustomerAction);

            // AF-05: the customer may try another card.
            case GatewayOutcomes.Declined:
                return await DeclineAsync(bill, payment, result.Code, result.Value?.Payment?.PaymentId);

            // The company may have acted; the payment stays pending until its outcome is settled (FR-GW-16).
            case GatewayOutcomes.Unavailable when reading || result.OutcomeUnknown:
                return Answer(bill, BillPaymentMessages.Processing);

            // AF-04: the company did not act; the card fields are loaded again, from the next account.
            default:
                await transactions.RunAsync(async () =>
                {
                    payment.Fail(PaymentFailureKind.CompanyFailure, result.Code, null, clock.GetUtcNow());
                    bill.PayAccountFailed(bill.PayAccount!);
                    bill.ReleasePayAttempt();

                    return (await payments.UpdateAsync(payment, CancellationToken.None)).Success &&
                           (await bills.UpdateAsync(bill, CancellationToken.None)).Success;
                }, CancellationToken.None);

                return New.WithError(BillPaymentMessages.CardAccountFailed);
        }
    }

    private async Task<DataOutput<BillPageCommandOutput?>> DeclineAsync(Bill bill, Payment payment, string? code,
        string? companyReference)
    {
        await renewals.DeclineAsync(payment, PaymentFailureKind.Decline, code, companyReference);
        bill.ReleasePayAttempt();
        await bills.UpdateAsync(bill, CancellationToken.None);

        return New.WithError(code == GatewayErrorCodes.CardCurrencyMismatch
            ? BillPaymentMessages.CardCurrencyMismatch
            : BillPaymentMessages.Declined);
    }

    private Task SaveAsync(Bill bill, Payment payment) => transactions.RunAsync(async () =>
        (await payments.UpdateAsync(payment, CancellationToken.None)).Success &&
        (await bills.UpdateAsync(bill, CancellationToken.None)).Success, CancellationToken.None);

    /// <summary>The company's customer the bill's customer already has at the account, to pay under.</summary>
    private Task<string?> CustomerTokenAsync(Bill bill, PaymentAccount account, CancellationToken cancellationToken)
    {
        var customerId = bill.Customer.Id;
        var accountId = account.Id;

        return methods.Query()
            .Where(x => x.Customer.Id == customerId && x.PaymentAccount.Id == accountId &&
                        x.State == SavedMethodState.Usable)
            .Select(x => x.CompanyCustomerToken).FirstOrDefaultAsync(cancellationToken);
    }

    /// <summary>The customer's usable saved card <paramref name="methodId" />.</summary>
    public Task<PaymentMethod?> MethodAsync(Guid customerId, Guid methodId, CancellationToken cancellationToken) =>
        methods.Query().Include(x => x.PaymentAccount).Include(x => x.Customer)
            .FirstOrDefaultAsync(x => x.PublicId == methodId && x.Customer.PublicId == customerId &&
                                      x.State == SavedMethodState.Usable && x.Kind == SavedMethodKind.Card,
                cancellationToken);

    public static DataOutput<BillPageCommandOutput?> Answer(Bill bill, string message, CardEntryView? cardEntry = null,
        string? customerAction = null) =>
        New.WithData(new BillPageCommandOutput
        {
            Bill = BillPageView.From(bill),
            CardEntry = cardEntry,
            CustomerAction = customerAction
        }).WithMessage(message);
}

/// <summary>UC-30 step 2 on the bill's page.</summary>
public class PrepareBillCardEntryCommandHandler(BillPayments payments)
    : ICommandHandlerAsync<PrepareBillCardEntryCommand, BillPageCommandOutput>
{
    public async Task<DataOutput<BillPageCommandOutput?>> HandleAsync(PrepareBillCardEntryCommand command,
        CancellationToken cancellationToken = default)
    {
        if (await payments.FindAsync(x => x.PublicId == command.BillId, cancellationToken) is not { } bill)
        {
            return DataOutput<BillPageCommandOutput?>.New.WithError(BillPaymentMessages.NotFound);
        }

        return await payments.RefusalAsync(bill, cancellationToken) is { } refusal
            ? DataOutput<BillPageCommandOutput?>.New.WithError(refusal)
            : await payments.PrepareCardEntryAsync(bill, cancellationToken);
    }
}

/// <summary>UC-30 steps 3 and 4 on the bill's page.</summary>
public class PayBillCommandHandler(BillPayments payments) : ICommandHandlerAsync<PayBillCommand, BillPageCommandOutput>
{
    public async Task<DataOutput<BillPageCommandOutput?>> HandleAsync(PayBillCommand command,
        CancellationToken cancellationToken = default)
    {
        if (await payments.FindAsync(x => x.PublicId == command.BillId, cancellationToken) is not { } bill)
        {
            return DataOutput<BillPageCommandOutput?>.New.WithError(BillPaymentMessages.NotFound);
        }

        // The card fields loaded are the attempt's: a bank step left behind belongs to an earlier one.
        return await payments.RefusalAsync(bill, cancellationToken) is { } refusal
            ? DataOutput<BillPageCommandOutput?>.New.WithError(refusal)
            : await payments.PayWithCardAsync(bill, command.EntryToken);
    }
}

/// <summary>UC-30: the page asks again after the customer's bank step.</summary>
public class RefreshBillCommandHandler(BillPayments payments)
    : ICommandHandlerAsync<RefreshBillCommand, BillPageCommandOutput>
{
    public async Task<DataOutput<BillPageCommandOutput?>> HandleAsync(RefreshBillCommand command,
        CancellationToken cancellationToken = default) =>
        await payments.FindAsync(x => x.PublicId == command.BillId, cancellationToken) is { } bill
            ? await payments.RefreshAsync(bill, cancellationToken)
            : DataOutput<BillPageCommandOutput?>.New.WithError(BillPaymentMessages.NotFound);
}

/// <summary>UC-30 in the customer's session, with a saved card (AF-03, AF-06).</summary>
public class PayCustomerBillCommandHandler(BillPayments payments)
    : ICommandHandlerAsync<PayCustomerBillCommand, BillPageCommandOutput>
{
    public async Task<DataOutput<BillPageCommandOutput?>> HandleAsync(PayCustomerBillCommand command,
        CancellationToken cancellationToken = default)
    {
        var output = DataOutput<BillPageCommandOutput?>.New;

        if (await payments.FindAsync(x => x.PublicId == command.BillId && x.Customer.PublicId == command.CustomerId &&
                                          x.Customer.DeletedAt == null, cancellationToken) is not { } bill)
        {
            return output.WithError(BillPaymentMessages.NotFound);
        }

        if (await payments.MethodAsync(command.CustomerId, command.MethodId, cancellationToken) is not { } method)
        {
            return output.WithError(BillPaymentMessages.MethodNotFound);
        }

        return await payments.RefusalAsync(bill, cancellationToken) is { } refusal
            ? output.WithError(refusal)
            : await payments.PayWithMethodAsync(bill, method);
    }
}
