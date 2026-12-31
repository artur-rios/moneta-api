using ArturRios.Billing.Gateway;
using ArturRios.Data.Relational.Core.Interfaces;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Shared.Apps;
using ArturRios.Moneta.Shared.Checkouts;
using ArturRios.Moneta.Shared.Data;
using ArturRios.Moneta.Shared.Links;
using ArturRios.Moneta.Shared.Messages;
using ArturRios.Moneta.Shared.Payments;
using Microsoft.EntityFrameworkCore;

namespace ArturRios.Moneta.Command.Handlers;

/// <summary>What applying a company's event came to (FR-GW-13).</summary>
public enum EventApplication
{
    /// <summary>Applied, or it named nothing waiting here: it is not applied again.</summary>
    Applied,

    /// <summary>What it names could not be settled now: the company sends it again.</summary>
    Later,

    /// <summary>A kind no use case here applies yet.</summary>
    Unhandled
}

/// <summary>What a payment attempt came to: a message, or an error; and the bank's step, when there is one.</summary>
public sealed record CardOutcome(string? Message, string? Error, string? CustomerAction = null)
{
    public static CardOutcome Failed(string error) => new(null, error);
}

/// <summary>
///     UC-20 steps 6 to 13: a checkout is paid by card at the account its card fields were loaded from. The payment is
///     written, with its idempotency key, before the company is called (FR-GW-06); the company's answer is recorded
///     after it, and a paid checkout is completed in one transaction (FR-CK-22 – FR-CK-25, FR-CK-35). Manual Pix
///     (UC-24, <see cref="ManualPixPayments" />) starts, completes and fails a checkout through the same three steps.
/// </summary>
public sealed class CheckoutPayments(
    CheckoutPages pages,
    IAsyncRepository<Checkout, long> checkouts,
    IAsyncRepository<Customer, long> customers,
    IAsyncRepository<PaymentMethod, long> methods,
    IAsyncRepository<Subscription, long> subscriptions,
    IAsyncRepository<Bill, long> bills,
    IAsyncRepository<Payment, long> payments,
    IPaymentGateways gateways,
    IEventRecorder events,
    IUiLinks links,
    ITransactions transactions,
    TimeProvider clock)
{
    /// <summary>The checkout's customer, or the seller's customer with its email (FR-CU-01), ignoring case.</summary>
    public Task<Customer?> FindCustomerAsync(Checkout checkout, CancellationToken cancellationToken) =>
        pages.CustomerAsync(checkout, cancellationToken);

    /// <summary>The seller's live customer with <paramref name="email" />, ignoring case (FR-CU-01).</summary>
    public Task<Customer?> FindCustomerAsync(Seller seller, string email, CancellationToken cancellationToken) =>
        pages.CustomerAsync(seller, email, cancellationToken);

    /// <summary>
    ///     FR-CK-37, BR-58: the page gave a customer's email the app did not vouch for, and its code has not come back,
    ///     so no payment may join that customer yet.
    /// </summary>
    public async Task<bool> EmailUnprovenAsync(Checkout checkout, CancellationToken cancellationToken) =>
        checkout is { Customer: null, EmailFixed: false, EmailConfirmedAt: null, Email: not null } &&
        await FindCustomerAsync(checkout, cancellationToken) is not null;

    /// <summary>FR-CK-25: a plan's trial, once per customer and product.</summary>
    public static bool TrialAvailable(Checkout checkout, Customer? customer) => checkout.TrialAvailableTo(customer);

    /// <summary>
    ///     FR-CK-11: a one-off product is paid; a plan saves its card, without a charge in its trial or when nothing is
    ///     due, and paid at once otherwise (AF-10).
    /// </summary>
    public static CardEntryModes ModeFor(Checkout checkout, Customer? customer) =>
        checkout.Price.Product.Kind == ProductKind.OneOff ? CardEntryModes.Pay
        : TrialAvailable(checkout, customer) || checkout.Total == 0 ? CardEntryModes.Save
        : CardEntryModes.PayAndSave;

    /// <summary>A one-off product a coupon makes free is had without a card.</summary>
    public static bool IsFree(Checkout checkout) =>
        checkout.Price.Product.Kind == ProductKind.OneOff && checkout.Total == 0;

    /// <summary>The company's customer the seller's customer already has at the account, to save the card under.</summary>
    public async Task<string?> CustomerTokenAsync(Customer? customer, PaymentAccount account,
        CancellationToken cancellationToken)
    {
        if (customer is null || customer.Id == 0)
        {
            return null;
        }

        return await methods.Query()
            .Where(x => x.Customer.Id == customer.Id && x.PaymentAccount.Id == account.Id &&
                        x.State == SavedMethodState.Usable)
            .Select(x => x.CompanyCustomerToken)
            .FirstOrDefaultAsync(cancellationToken);
    }

    /// <summary>Saves the checkout alone; <see langword="false" /> when another request changed it meanwhile.</summary>
    public async Task<bool> SaveAsync(Checkout checkout) =>
        (await checkouts.UpdateAsync(checkout, CancellationToken.None)).Success;

    /// <summary>Steps 6 to 13, on an Open or Failed checkout with the customer's details.</summary>
    public async Task<CardOutcome> PayAsync(Checkout checkout, string? entryToken, CancellationToken cancellationToken)
    {
        var free = IsFree(checkout);
        ICardGateway? gateway = null;

        if (!free)
        {
            if (checkout.AttemptKey is null || checkout.PaymentAccount is null)
            {
                return CardOutcome.Failed(CheckoutPageMessages.CardEntryMissing);
            }

            if (string.IsNullOrWhiteSpace(entryToken))
            {
                return CardOutcome.Failed(CheckoutPageMessages.EntryTokenRequired);
            }

            gateway = gateways.CardGateway(checkout.PaymentAccount);

            // AF-06: the account cannot be used now; the card fields are loaded from the next one.
            if (gateway is null)
            {
                checkout.AccountFailed(checkout.PaymentAccount);
                checkout.Release();
                await SaveAsync(checkout);

                return CardOutcome.Failed(CheckoutPageMessages.CardAccountFailed);
            }
        }

        var now = clock.GetUtcNow();
        var existing = await FindCustomerAsync(checkout, cancellationToken);
        var customer = existing ?? NewCustomer(checkout, now);
        var mode = ModeFor(checkout, customer);
        var trial = mode == CardEntryModes.Save && TrialAvailable(checkout, customer);
        var bill = trial ? null : Bill.ForCheckout(checkout, customer, now);
        var payment = bill is { Total: > 0 } ? Payment.Start(bill, checkout.PaymentAccount!, checkout.AttemptKey!.Value, now) : null;
        var customerToken = free ? null : await CustomerTokenAsync(existing, checkout.PaymentAccount!, cancellationToken);

        if (!await ClaimAsync(checkout, customer, existing is null, bill, payment, x => x.Process(), cancellationToken))
        {
            return CardOutcome.Failed(CheckoutPageMessages.NotPayable);
        }

        if (free)
        {
            return await CompleteAsync(checkout, null, trial: false, null, null);
        }

        // From here the company may act: the attempt is seen through even if the customer leaves.
        var result = await gateway!.ConfirmCardAsync(new CardConfirmationRequest
        {
            EntryToken = entryToken!,
            Amount = new Money(mode == CardEntryModes.Save ? 0 : checkout.Total!.Value, checkout.Currency!),
            Mode = mode,
            Reference = (payment?.PublicId ?? checkout.PublicId).ToString(),
            IdempotencyKey = checkout.AttemptKey!.Value.ToString(),
            CustomerToken = customerToken
        }, CancellationToken.None);

        return await SettleAsync(checkout, payment, trial, result, reading: false);
    }

    /// <summary>FR-CK-22: the seller's new customer for a checkout whose email is no customer's yet, with the app's reference.</summary>
    internal static Customer NewCustomer(Checkout checkout, DateTimeOffset now) => Customer.Create(checkout.Seller,
        checkout.Email!, checkout.CustomerName!, checkout.BillingCountry!, checkout.Reference, now,
        checkout.BillingCountry == "BR" ? checkout.TaxNumber : null);

    /// <summary>
    ///     A payment starts on the checkout, whatever its method: the customer when <paramref name="created" />, the
    ///     bill and the payment are saved, an earlier attempt's open bill is void, and <paramref name="begin" /> sets
    ///     what the checkout now waits for. The checkout is claimed: of two payments at once, one saves and the
    ///     other's stamp no longer matches.
    /// </summary>
    /// <returns><see langword="false" />, saving nothing, when another request changed the checkout meanwhile.</returns>
    internal Task<bool> ClaimAsync(Checkout checkout, Customer customer, bool created, Bill? bill, Payment? payment,
        Action<Checkout> begin, CancellationToken cancellationToken)
    {
        var previous = checkout.Bill is { State: BillState.Open } open ? open : null;

        return transactions.RunAsync(async () =>
        {
            if (created && !(await customers.CreateAsync(customer, CancellationToken.None)).Success)
            {
                return false;
            }

            if (bill is not null && !(await bills.CreateAsync(bill, CancellationToken.None)).Success)
            {
                return false;
            }

            if (payment is not null && !(await payments.CreateAsync(payment, CancellationToken.None)).Success)
            {
                return false;
            }

            previous?.Void();
            checkout.Resolve(customer);
            begin(checkout);

            if (bill is not null)
            {
                checkout.Bills(bill);
            }

            return (await checkouts.UpdateAsync(checkout, CancellationToken.None)).Success;
        }, cancellationToken);
    }

    /// <summary>Step 8: the customer is back from their bank's step; the confirmation is read back (FR-GW-17).</summary>
    public async Task<CardOutcome> RefreshAsync(Checkout checkout, CancellationToken cancellationToken)
    {
        if (checkout is not { State: CheckoutState.Processing, ConfirmationId: { } confirmationId, PaymentAccount: { } account })
        {
            return new CardOutcome(checkout.State == CheckoutState.Processing ? CheckoutPageMessages.Processing
                : CheckoutPageMessages.Retrieved, null);
        }

        return (await ReadBackAsync(checkout, account, confirmationId, cancellationToken)).Outcome;
    }

    /// <summary>
    ///     FR-GW-17: a confirmation still waiting is read back from its company and settled by what it answers;
    ///     <c>Read</c> is <see langword="false" /> when the company could not answer.
    /// </summary>
    private async Task<(bool Read, CardOutcome Outcome)> ReadBackAsync(Checkout checkout, PaymentAccount account,
        string confirmationId, CancellationToken cancellationToken)
    {
        if (gateways.CardGateway(account) is not { } gateway)
        {
            return (false, new CardOutcome(CheckoutPageMessages.Processing, null));
        }

        var payment = await CurrentPaymentAsync(checkout, cancellationToken);
        var trial = checkout.Price.Product.Kind == ProductKind.Plan && checkout.Bill is null;
        var result = await gateway.GetCardConfirmationAsync(confirmationId, CancellationToken.None);

        return (result.Outcome != GatewayOutcomes.Unavailable,
            await SettleAsync(checkout, payment, trial, result, reading: true));
    }

    /// <summary>The payment of the checkout's current attempt, by its idempotency key.</summary>
    private Task<Payment?> CurrentPaymentAsync(Checkout checkout, CancellationToken cancellationToken)
    {
        var key = checkout.AttemptKey;

        return payments.Query().FirstOrDefaultAsync(x => x.IdempotencyKey == key, cancellationToken);
    }

    /// <summary>
    ///     Up to <paramref name="count" /> checkouts whose payment's outcome the company left unknown (AF-16), started
    ///     before <paramref name="startedBefore" />, oldest first.
    /// </summary>
    public Task<List<Checkout>> UnsettledAsync(DateTimeOffset startedBefore, int count,
        CancellationToken cancellationToken)
    {
        var pending = payments.Query()
            .Where(x => x.State == PaymentState.Pending && x.CreatedAt <= startedBefore);

        return pages.ListAsync(x => x.State == CheckoutState.Processing && x.ConfirmationId == null &&
                                    pending.Any(payment => payment.IdempotencyKey == x.AttemptKey),
            count, cancellationToken);
    }

    /// <summary>
    ///     AF-16 (FR-GW-16): an attempt whose outcome the company left unknown is settled by the payment the company holds
    ///     under its reference, once the gateway package's search delay has passed.
    /// </summary>
    /// <returns><see langword="false" /> when the company could not be asked; the next pass asks again.</returns>
    public async Task<bool> SettleUnknownAsync(Checkout checkout, CancellationToken cancellationToken)
    {
        if (checkout is not { State: CheckoutState.Processing, ConfirmationId: null, PaymentAccount: { } account } ||
            await CurrentPaymentAsync(checkout, cancellationToken) is not { State: PaymentState.Pending } payment)
        {
            return true;
        }

        if (gateways.Gateway(account) is not { } gateway)
        {
            return false;
        }

        var found = await gateway.FindPaymentAsync(payment.PublicId.ToString(), CancellationToken.None);

        if (found.Outcome != GatewayOutcomes.Succeeded)
        {
            return false;
        }

        await ApplyFoundAsync(checkout, payment, found.Value);

        return true;
    }

    /// <summary>
    ///     A payment found at the company, or none, settles an attempt whose outcome was unknown: none found means the
    ///     company never took it, a company failure (AF-06); a payment found is applied as if the call had answered it.
    /// </summary>
    private async Task<CardOutcome> ApplyFoundAsync(Checkout checkout, Payment payment, GatewayPayment? found)
    {
        var now = clock.GetUtcNow();

        switch (found?.State)
        {
            case null:
                await transactions.RunAsync(async () =>
                {
                    payment.Fail(PaymentFailureKind.CompanyFailure, null, null, now);
                    checkout.AccountFailed(checkout.PaymentAccount!);
                    checkout.Release();

                    return (await checkouts.UpdateAsync(checkout, CancellationToken.None)).Success;
                }, CancellationToken.None);

                return CardOutcome.Failed(CheckoutPageMessages.CardAccountFailed);

            // A card saved with this payment is not known here: the subscription starts without a default method.
            case GatewayPaymentStates.Succeeded:
                return await CompleteAsync(checkout, payment, trial: false, null, found.PaymentId);

            // AF-08: a step only the customer could take was never shown to them, so it was abandoned.
            case GatewayPaymentStates.Failed or GatewayPaymentStates.Canceled or GatewayPaymentStates.NeedsCustomer:
                return await DeclineAsync(checkout, payment, null, found.PaymentId, now);

            default:
                payment.Reference(found.PaymentId);
                await checkouts.UpdateAsync(checkout, CancellationToken.None);

                return new CardOutcome(CheckoutPageMessages.Processing, null);
        }
    }

    /// <summary>
    ///     FR-GW-16, FR-GW-17: a verified company event about a checkout's payment or card. One that names nothing
    ///     waiting here, such as an attempt already settled by the company's answer, is applied by changing nothing.
    /// </summary>
    public async Task<EventApplication> ApplyAsync(PaymentAccount account, GatewayEvent @event,
        CancellationToken cancellationToken)
    {
        switch (@event.Type)
        {
            case GatewayEventTypes.MethodSaved or GatewayEventTypes.MethodSaveFailed:
            {
                var waiting = await pages.FindAsync(x => x.State == CheckoutState.Processing &&
                                                         x.PaymentAccount!.Id == account.Id &&
                                                         x.ConfirmationId == @event.ObjectId, cancellationToken);

                return waiting is null || (await ReadBackAsync(waiting, account, @event.ObjectId, cancellationToken)).Read
                    ? EventApplication.Applied
                    : EventApplication.Later;
            }

            case GatewayEventTypes.PaymentSucceeded or GatewayEventTypes.PaymentFailed
                or GatewayEventTypes.PaymentNeedsCustomer:
            {
                var reference = Guid.TryParse(@event.Reference, out var parsed) ? parsed : (Guid?)null;
                var payment = await payments.Query().Include(x => x.Bill)
                    .FirstOrDefaultAsync(x => x.PaymentAccount!.Id == account.Id && x.State == PaymentState.Pending &&
                                              (x.CompanyReference == @event.ObjectId || x.PublicId == reference),
                        cancellationToken);
                var billId = payment?.Bill.Id;
                var checkout = payment is null
                    ? null
                    : await pages.FindAsync(x => x.Bill!.Id == billId, cancellationToken);

                // UC-25 AF-06: the checkout ended while its payment waited (FR-CK-30).
                if (checkout is { State: CheckoutState.Expired or CheckoutState.Canceled })
                {
                    await SettleLateAsync(payment!, @event);

                    return EventApplication.Applied;
                }

                if (checkout is not { State: CheckoutState.Processing })
                {
                    return EventApplication.Applied;
                }

                if (checkout.ConfirmationId is { } confirmationId)
                {
                    return (await ReadBackAsync(checkout, account, confirmationId, cancellationToken)).Read
                        ? EventApplication.Applied
                        : EventApplication.Later;
                }

                // AF-16: the attempt's outcome was unknown; the company's event settles it (FR-GW-16).
                if (@event.Type != GatewayEventTypes.PaymentNeedsCustomer)
                {
                    await ApplyFoundAsync(checkout, payment!, new GatewayPayment
                    {
                        PaymentId = @event.ObjectId,
                        Amount = new Money(payment!.Amount, checkout.Currency!),
                        State = @event.Type == GatewayEventTypes.PaymentSucceeded
                            ? GatewayPaymentStates.Succeeded
                            : GatewayPaymentStates.Failed
                    });
                }

                return EventApplication.Applied;
            }

            // Refunds, disputes and saved cards' changes are applied by their own use cases.
            default:
                return EventApplication.Unhandled;
        }
    }

    /// <summary>
    ///     UC-25 AF-06: a payment the company settles after its checkout expired or was canceled. One it confirms is owed
    ///     back in full (FR-CK-30), which UC-34's automatic refunds make; the checkout stays ended and nothing starts.
    /// </summary>
    private async Task SettleLateAsync(Payment payment, GatewayEvent @event)
    {
        var now = clock.GetUtcNow();

        switch (@event.Type)
        {
            case GatewayEventTypes.PaymentSucceeded:
                payment.SucceedLate(@event.ObjectId, now);
                break;
            case GatewayEventTypes.PaymentFailed:
                payment.Fail(PaymentFailureKind.Decline, null, @event.ObjectId, now);
                break;
            default:
                return;
        }

        await payments.UpdateAsync(payment, CancellationToken.None);
    }

    private async Task<CardOutcome> SettleAsync(Checkout checkout, Payment? payment, bool trial,
        GatewayResult<CardConfirmation> result, bool reading)
    {
        var now = clock.GetUtcNow();

        switch (result.Outcome)
        {
            case GatewayOutcomes.Succeeded when result.Value!.Payment is { State: GatewayPaymentStates.Failed or GatewayPaymentStates.Canceled }:
                return await DeclineAsync(checkout, payment, null, result.Value.Payment.PaymentId, now);

            // Settled later from the company's notification, or read back by its confirmation (FR-GW-17).
            case GatewayOutcomes.Succeeded when result.Value!.Payment is { State: GatewayPaymentStates.Pending }:
                payment?.Reference(result.Value.Payment.PaymentId);
                checkout.Confirming(result.Value.ConfirmationId);
                await checkouts.UpdateAsync(checkout, CancellationToken.None);

                return new CardOutcome(CheckoutPageMessages.Processing, null);

            case GatewayOutcomes.Succeeded:
                return await CompleteAsync(checkout, payment, trial, result.Value!.Method, result.Value.Payment?.PaymentId);

            case GatewayOutcomes.NeedsCustomer:
                payment?.Reference(result.Value?.Payment?.PaymentId);
                checkout.AwaitCustomer(result.Value?.ConfirmationId ?? checkout.ConfirmationId!);
                await checkouts.UpdateAsync(checkout, CancellationToken.None);

                return new CardOutcome(CheckoutPageMessages.NeedsCustomer, null, result.CustomerAction);

            case GatewayOutcomes.Declined:
                return await DeclineAsync(checkout, payment, result.Code, result.Value?.Payment?.PaymentId, now);

            // AF-16: the company may have acted; the payment stays pending until its outcome is settled (FR-GW-16).
            case GatewayOutcomes.Unavailable when reading || (result.OutcomeUnknown && payment is not null):
                return new CardOutcome(CheckoutPageMessages.Processing, null);

            // AF-06: the company did not act; the card fields are loaded again, from the next account. A card saved with
            // its outcome unknown charged nothing and is tried again at the same account, never elsewhere (FR-GW-16).
            default:
                await transactions.RunAsync(async () =>
                {
                    payment?.Fail(PaymentFailureKind.CompanyFailure, result.Code, null, now);

                    if (!result.OutcomeUnknown && checkout.PaymentAccount is { } account)
                    {
                        checkout.AccountFailed(account);
                    }

                    checkout.Release();

                    return (await checkouts.UpdateAsync(checkout, CancellationToken.None)).Success;
                }, CancellationToken.None);

                return CardOutcome.Failed(CheckoutPageMessages.CardAccountFailed);
        }
    }

    /// <summary>AF-08, AF-15 (FR-CK-13): the checkout fails; it is never tried at another account.</summary>
    private async Task<CardOutcome> DeclineAsync(Checkout checkout, Payment? payment, string? code,
        string? companyReference, DateTimeOffset now)
    {
        await FailAsync(checkout, code, () => payment?.Fail(PaymentFailureKind.Decline, code, companyReference, now));

        return CardOutcome.Failed(code == GatewayErrorCodes.CardCurrencyMismatch
            ? CheckoutPageMessages.CardCurrencyMismatch
            : CheckoutPageMessages.Declined);
    }

    /// <summary>
    ///     A checkout's payment failed, whatever its method: <paramref name="settle" /> records it on the payment, the
    ///     checkout is Failed with <paramref name="code" />, from which the customer may try again until it expires
    ///     (FR-CK-21), and the app is told in the same save (FR-EV-05).
    /// </summary>
    /// <returns><see langword="false" /> when another change to the checkout was saved first.</returns>
    internal Task<bool> FailAsync(Checkout checkout, string? code, Action settle) =>
        transactions.RunAsync(async () =>
        {
            settle();
            checkout.Fail(code);

            // The recorder adds the event to this save (FR-EV-01).
            await events.RecordAsync(checkout.Seller, EventTypes.CheckoutFailed, View(checkout), CancellationToken.None);

            return (await checkouts.UpdateAsync(checkout, CancellationToken.None)).Success;
        }, CancellationToken.None);

    /// <summary>
    ///     Steps 9 to 13: the card is saved, the subscription starts or the bill is paid, the coupon counts a use, and the
    ///     app is told (FR-CK-23 – FR-CK-25, FR-CK-35, FR-CP-07).
    /// </summary>
    /// <param name="confirmedBy">
    ///     UC-24 step 7: the member who confirmed a manual Pix payment by hand, recorded with it in the same save
    ///     (FR-CK-20, FR-RP-04); none for a payment its company settled.
    /// </param>
    internal async Task<CardOutcome> CompleteAsync(Checkout checkout, Payment? payment, bool trial, SavedMethod? saved,
        string? companyReference, Guid? confirmedBy = null)
    {
        var now = clock.GetUtcNow();
        var customer = checkout.Customer!;
        var bill = checkout.Bill;

        var completed = await transactions.RunAsync(async () =>
        {
            PaymentMethod? card = null;

            if (saved is not null && checkout.PaymentAccount is { } account)
            {
                card = PaymentMethod.Card(customer, account, saved.Token, saved.CustomerToken, saved.Brand, saved.Last4,
                    saved.ExpiryMonth, saved.ExpiryYear, saved.IssuerCountry, now);

                if (!(await methods.CreateAsync(card, CancellationToken.None)).Success)
                {
                    return false;
                }
            }

            Subscription? subscription = null;

            if (checkout.Price.Product.Kind == ProductKind.Plan)
            {
                subscription = Subscription.Start(checkout, customer, card, trial, now);

                if (!(await subscriptions.CreateAsync(subscription, CancellationToken.None)).Success)
                {
                    return false;
                }

                bill?.BelongTo(subscription);
            }

            bill?.MarkPaid(now);

            if (payment is not null && confirmedBy is { } member)
            {
                payment.Confirm(member, now);
                payment.RecordSettlement(member, now);
            }
            else
            {
                payment?.Succeed(companyReference, now, card);
            }

            checkout.Coupon?.CountUse();
            checkout.Paid(subscription, bill);

            // The recorder adds the events to the checkout's save (FR-EV-01).
            await events.RecordAsync(checkout.Seller, EventTypes.CheckoutPaid, View(checkout), CancellationToken.None);

            if (subscription is not null)
            {
                await events.RecordAsync(checkout.Seller, EventTypes.SubscriptionCreated,
                    AppSubscriptionView.From(subscription), CancellationToken.None);
            }
            else if (bill is not null)
            {
                await events.RecordAsync(checkout.Seller, EventTypes.BillPaid, AppBillView.From(bill),
                    CancellationToken.None);
            }

            return (await checkouts.UpdateAsync(checkout, CancellationToken.None)).Success;
        }, CancellationToken.None);

        return completed
            ? new CardOutcome(CheckoutPageMessages.Paid, null)
            : new CardOutcome(CheckoutPageMessages.Processing, null);
    }

    private AppCheckoutView View(Checkout checkout) => AppCheckoutView.From(checkout, links.Checkout(checkout.PublicId));
}
