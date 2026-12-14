using ArturRios.Billing.Gateway;
using ArturRios.Data.Relational.Core.Interfaces;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Shared.Apps;
using ArturRios.Moneta.Shared.Data;
using ArturRios.Moneta.Shared.Links;
using ArturRios.Moneta.Shared.Messages;
using ArturRios.Moneta.Shared.Payments;
using Microsoft.EntityFrameworkCore;

namespace ArturRios.Moneta.Command.Handlers;

/// <summary>What a payment attempt came to: a message, or an error; and the bank's step, when there is one.</summary>
public sealed record CardOutcome(string? Message, string? Error, string? CustomerAction = null)
{
    public static CardOutcome Failed(string error) => new(null, error);
}

/// <summary>
///     UC-20 steps 6 to 13: a checkout is paid by card at the account its card fields were loaded from. The payment is
///     written, with its idempotency key, before the company is called (FR-GW-06); the company's answer is recorded
///     after it, and a paid checkout is completed in one transaction (FR-CK-22 – FR-CK-25, FR-CK-35).
/// </summary>
public sealed class CheckoutPayments(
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
    public async Task<Customer?> FindCustomerAsync(Checkout checkout, CancellationToken cancellationToken)
    {
        if (checkout.Customer is not null || checkout.Email is null)
        {
            return checkout.Customer;
        }

        var sellerId = checkout.Seller.Id;
        var email = Customer.Normalize(checkout.Email);

        return await customers.Query()
            .FirstOrDefaultAsync(x => x.SellerId == sellerId && x.NormalizedEmail == email && x.DeletedAt == null,
                cancellationToken);
    }

    /// <summary>FR-CK-25: a plan's trial, once per customer and product.</summary>
    public static bool TrialAvailable(Checkout checkout, Customer? customer) =>
        checkout.Price.Product.Kind == ProductKind.Plan && checkout.Price.TrialDays > 0 &&
        customer?.HadTrialOf(checkout.Price.Product.Id) != true;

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

            if (gateway is null)
            {
                return CardOutcome.Failed(CheckoutPageMessages.CardUnavailable);
            }
        }

        var now = clock.GetUtcNow();
        var existing = await FindCustomerAsync(checkout, cancellationToken);
        var customer = existing ?? Customer.Create(checkout.Seller, checkout.Email!, checkout.CustomerName!,
            checkout.BillingCountry!, checkout.Reference, now, checkout.BillingCountry == "BR" ? checkout.TaxNumber : null);
        var mode = ModeFor(checkout, customer);
        var trial = mode == CardEntryModes.Save && TrialAvailable(checkout, customer);
        var previous = checkout.Bill is { State: BillState.Open } open ? open : null;
        var bill = trial ? null : Bill.ForCheckout(checkout, customer, now);
        var payment = bill is { Total: > 0 } ? Payment.Start(bill, checkout.PaymentAccount!, checkout.AttemptKey!.Value, now) : null;
        var customerToken = free ? null : await CustomerTokenAsync(existing, checkout.PaymentAccount!, cancellationToken);

        // The checkout is claimed: of two payments at once, one saves and the other's stamp no longer matches.
        var claimed = await transactions.RunAsync(async () =>
        {
            if (existing is null && !(await customers.CreateAsync(customer, CancellationToken.None)).Success)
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
            checkout.Process();

            if (bill is not null)
            {
                checkout.Bills(bill);
            }

            return (await checkouts.UpdateAsync(checkout, CancellationToken.None)).Success;
        }, cancellationToken);

        if (!claimed)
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

    /// <summary>Step 8: the customer is back from their bank's step; the confirmation is read back (FR-GW-17).</summary>
    public async Task<CardOutcome> RefreshAsync(Checkout checkout, CancellationToken cancellationToken)
    {
        if (checkout is not { State: CheckoutState.Processing, ConfirmationId: { } confirmationId, PaymentAccount: { } account })
        {
            return new CardOutcome(checkout.State == CheckoutState.Processing ? CheckoutPageMessages.Processing
                : CheckoutPageMessages.Retrieved, null);
        }

        if (gateways.CardGateway(account) is not { } gateway)
        {
            return new CardOutcome(CheckoutPageMessages.Processing, null);
        }

        var key = checkout.AttemptKey;
        var payment = await payments.Query().FirstOrDefaultAsync(x => x.IdempotencyKey == key, cancellationToken);
        var trial = checkout.Price.Product.Kind == ProductKind.Plan && checkout.Bill is null;
        var result = await gateway.GetCardConfirmationAsync(confirmationId, CancellationToken.None);

        return await SettleAsync(checkout, payment, trial, result, reading: true);
    }

    private async Task<CardOutcome> SettleAsync(Checkout checkout, Payment? payment, bool trial,
        GatewayResult<CardConfirmation> result, bool reading)
    {
        var now = clock.GetUtcNow();

        switch (result.Outcome)
        {
            case GatewayOutcomes.Succeeded when result.Value!.Payment is { State: GatewayPaymentStates.Failed or GatewayPaymentStates.Canceled }:
                return await DeclineAsync(checkout, payment, null, result.Value.Payment.PaymentId, now);

            case GatewayOutcomes.Succeeded when result.Value!.Payment is { State: GatewayPaymentStates.Pending }:
                payment?.Reference(result.Value.Payment.PaymentId);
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

            // AF-07: the company did not act; the customer may try again.
            default:
                await transactions.RunAsync(async () =>
                {
                    payment?.Fail(PaymentFailureKind.CompanyFailure, result.Code, null, now);
                    checkout.Release();

                    return (await checkouts.UpdateAsync(checkout, CancellationToken.None)).Success;
                }, CancellationToken.None);

                return CardOutcome.Failed(CheckoutPageMessages.CardUnavailable);
        }
    }

    /// <summary>AF-08, AF-15 (FR-CK-13): the checkout fails; it is never tried at another account.</summary>
    private async Task<CardOutcome> DeclineAsync(Checkout checkout, Payment? payment, string? code,
        string? companyReference, DateTimeOffset now)
    {
        await transactions.RunAsync(async () =>
        {
            payment?.Fail(PaymentFailureKind.Decline, code, companyReference, now);
            checkout.Fail(code);

            // The recorder adds the event to this save (FR-EV-01).
            await events.RecordAsync(checkout.Seller, EventTypes.CheckoutFailed, View(checkout), CancellationToken.None);

            return (await checkouts.UpdateAsync(checkout, CancellationToken.None)).Success;
        }, CancellationToken.None);

        return CardOutcome.Failed(code == GatewayErrorCodes.CardCurrencyMismatch
            ? CheckoutPageMessages.CardCurrencyMismatch
            : CheckoutPageMessages.Declined);
    }

    /// <summary>
    ///     Steps 9 to 13: the card is saved, the subscription starts or the bill is paid, the coupon counts a use, and the
    ///     app is told (FR-CK-23 – FR-CK-25, FR-CK-35, FR-CP-07).
    /// </summary>
    private async Task<CardOutcome> CompleteAsync(Checkout checkout, Payment? payment, bool trial, SavedMethod? saved,
        string? companyReference)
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
            payment?.Succeed(companyReference, now, card);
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
