using System.Linq.Expressions;
using ArturRios.Billing.Gateway;
using ArturRios.Data.Relational.Core.Interfaces;
using ArturRios.Moneta.Command.Emails;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Shared.Apps;
using ArturRios.Moneta.Shared.Data;
using ArturRios.Moneta.Shared.Email;
using ArturRios.Moneta.Shared.Links;
using ArturRios.Moneta.Shared.Payments;
using Microsoft.EntityFrameworkCore;

namespace ArturRios.Moneta.Command.Handlers;

/// <summary>
///     UC-26: a subscription's next period is billed and charged without anyone acting. The default method is charged,
///     then the backup at once (FR-SB-04), each only through the account that saved it (FR-PM-06), each payment written
///     with its own idempotency key before its company is called (FR-GW-06). A charge whose outcome is unknown holds
///     the bill until it is settled (FR-GW-16); a bill no method pays makes the subscription PastDue (AF-01, AF-07).
/// </summary>
public sealed class Renewals(
    IAsyncRepository<Subscription, long> subscriptions,
    IAsyncRepository<Bill, long> bills,
    IAsyncRepository<Payment, long> payments,
    IAsyncRepository<OutgoingEmail, long> emails,
    IPaymentGateways gateways,
    IEventRecorder events,
    IEmailOutbox outbox,
    IUiLinks links,
    ITransactions transactions,
    TimeProvider clock,
    SubscriptionChanges changes)
{
    /// <summary>The reason a payment fails when only the customer could have authenticated it.</summary>
    public const string NeedsCustomerReason = "needs_customer";

    /// <summary>UC-30: how long a customer's bank step is waited for before its payment is given up.</summary>
    public static readonly TimeSpan BankStepTimeout = TimeSpan.FromDays(1);

    /// <summary>Up to <paramref name="count" /> subscriptions of active sellers <paramref name="where" /> matches, oldest first.</summary>
    public Task<List<Subscription>> ListAsync(Expression<Func<Subscription, bool>> where, int count,
        CancellationToken cancellationToken) =>
        Read().Where(x => x.Seller.State == SellerState.Active).Where(where).OrderBy(x => x.Id).Take(count)
            .ToListAsync(cancellationToken);

    /// <summary>
    ///     Up to <paramref name="count" /> subscriptions due for renewal (UC-26 step 2) whose next period has no bill
    ///     yet, of active sellers (AF-02).
    /// </summary>
    public Task<List<Subscription>> DueAsync(DateTimeOffset now, int count, CancellationToken cancellationToken)
    {
        var renewals = bills.Query().Where(x => x.Reason == BillReason.Renewal);

        return ListAsync(x => (x.State == SubscriptionState.Trialing || x.State == SubscriptionState.Active) &&
                              !x.CancelAtPeriodEnd && x.CurrentPeriodEnd <= now &&
                              !renewals.Any(bill => bill.Subscription!.Id == x.Id &&
                                                    bill.PeriodStart == x.CurrentPeriodEnd),
            count, cancellationToken);
    }

    /// <summary>
    ///     UC-26 steps 2 and 3: bills the next period, then charges it. Of two instances reaching the subscription, only
    ///     the one whose bill is saved charges it (AF-09).
    /// </summary>
    /// <returns><see langword="false" /> when it was not due, or another instance billed it.</returns>
    public async Task<bool> RenewAsync(Subscription subscription, CancellationToken cancellationToken)
    {
        if (!subscription.DueForRenewal(clock.GetUtcNow()))
        {
            return false;
        }

        var bill = subscription.BillNextPeriod();
        var billed = await transactions.RunAsync(async () =>
            (await bills.CreateAsync(bill, CancellationToken.None)).Success &&
            (await subscriptions.UpdateAsync(subscription, CancellationToken.None)).Success, cancellationToken);

        if (billed)
        {
            await AdvanceAsync(bill, attempt: 1, cancellationToken);
        }

        return billed;
    }

    /// <summary>
    ///     Charges an open bill on the next method of this attempt not yet tried, the default then the backup, until one
    ///     pays it, one's outcome is pending, or none is left: then the renewal fails (AF-01). Nothing is charged while a
    ///     payment's outcome is unknown (AF-03).
    /// </summary>
    /// <param name="bill">With its subscription, its methods and their accounts loaded.</param>
    /// <param name="attempt">1 for the renewal, then each retry's number (FR-SB-11).</param>
    public async Task AdvanceAsync(Bill bill, int attempt, CancellationToken cancellationToken)
    {
        var subscription = bill.Subscription!;
        var billId = bill.Id;
        var made = await payments.Query().Include(x => x.PaymentMethod).Where(x => x.Bill.Id == billId)
            .ToListAsync(cancellationToken);

        // A suspended or canceled subscription is charged only when the customer pays its bill (UC-30).
        if (bill.State != BillState.Open || made.Any(x => x.State == PaymentState.Pending) ||
            subscription.State is SubscriptionState.Suspended or SubscriptionState.Canceled)
        {
            return;
        }

        if (bill.Total == 0)
        {
            await PaidAsync(bill, null, null);

            return;
        }

        var tried = made.Where(x => x.Attempt == attempt).Select(x => x.PaymentMethod?.Id ?? x.PaymentMethodId)
            .ToHashSet();
        var methods = new[] { subscription.DefaultMethod, subscription.BackupMethod }
            .OfType<PaymentMethod>().Where(x => x.Usable && !tried.Contains(x.Id)).DistinctBy(x => x.Id);

        foreach (var method in methods)
        {
            switch (await ChargeAsync(bill, method, attempt))
            {
                case Charged.Paid or Charged.Waiting:
                    return;
            }
        }

        if (subscription.State != SubscriptionState.PastDue)
        {
            await FailAsync(bill);
        }
    }

    private enum Charged
    {
        Paid,
        Waiting,
        Failed
    }

    private async Task<Charged> ChargeAsync(Bill bill, PaymentMethod method, int attempt)
    {
        var payment = Payment.Charge(bill, method, attempt, clock.GetUtcNow());

        if (!(await payments.CreateAsync(payment, CancellationToken.None)).Success)
        {
            return Charged.Waiting;
        }

        if (gateways.Gateway(method.PaymentAccount) is not { } gateway)
        {
            await DeclineAsync(payment, PaymentFailureKind.CompanyFailure, null, null);

            return Charged.Failed;
        }

        // From here the company may act: the charge is seen through even if the scheduler stops.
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
                await PaidAsync(bill, payment, result.Value.PaymentId);

                return Charged.Paid;

            // Settled later by the company's notification or the settle job.
            case GatewayOutcomes.Succeeded when result.Value!.State == GatewayPaymentStates.Pending:
                payment.Reference(result.Value.PaymentId);
                await payments.UpdateAsync(payment, CancellationToken.None);

                return Charged.Waiting;

            case GatewayOutcomes.Succeeded:
                await DeclineAsync(payment, PaymentFailureKind.Decline, null, result.Value!.PaymentId);

                return Charged.Failed;

            // The issuer asks for a step the absent customer cannot take: they pay the bill themselves.
            case GatewayOutcomes.NeedsCustomer:
                await DeclineAsync(payment, PaymentFailureKind.Decline, NeedsCustomerReason, result.Value?.PaymentId);

                return Charged.Failed;

            case GatewayOutcomes.Declined:
                await DeclineAsync(payment, PaymentFailureKind.Decline, result.Code, null);

                return Charged.Failed;

            // AF-03: the company may have charged it; nothing else is charged until that is settled (FR-GW-16).
            case GatewayOutcomes.Unavailable when result.OutcomeUnknown:
                return Charged.Waiting;

            default:
                await DeclineAsync(payment, PaymentFailureKind.CompanyFailure, null, null);

                return Charged.Failed;
        }
    }

    /// <summary>A payment failed: a decline or a company failure (FR-GW-14), and the app is told.</summary>
    public Task DeclineAsync(Payment payment, PaymentFailureKind kind, string? reason, string? companyReference) =>
        transactions.RunAsync(async () =>
        {
            payment.Fail(kind, reason, companyReference, clock.GetUtcNow());
            await events.RecordAsync(payment.Bill.Seller, EventTypes.PaymentFailed, AppPaymentView.From(payment),
                CancellationToken.None);

            return (await payments.UpdateAsync(payment, CancellationToken.None)).Success;
        }, CancellationToken.None);

    /// <summary>
    ///     Step 7: the bill is paid and the subscription is Active in its new period; a PastDue one is reactivated. The
    ///     app is told, and every subscription sent says whether it gives access (FR-EV-13).
    /// </summary>
    public async Task PaidAsync(Bill bill, Payment? payment, string? companyReference)
    {
        var now = clock.GetUtcNow();
        var subscription = bill.Subscription!;
        var seller = bill.Seller;

        await transactions.RunAsync(async () =>
        {
            var overdue = subscription.State is SubscriptionState.PastDue or SubscriptionState.Suspended;

            var suspended = subscription.State == SubscriptionState.Suspended;

            bill.MarkPaid(now);
            payment?.Succeed(companyReference, now);

            if (suspended)
            {
                subscription.ReactivatedOn(now);
            }
            else
            {
                subscription.Renewed(bill);
            }

            await events.RecordAsync(seller, EventTypes.BillPaid, AppBillView.From(bill), CancellationToken.None);
            await events.RecordAsync(seller, EventTypes.SubscriptionRenewed, AppSubscriptionView.From(subscription),
                CancellationToken.None);

            if (overdue)
            {
                await events.RecordAsync(seller, EventTypes.SubscriptionReactivated,
                    AppSubscriptionView.From(subscription), CancellationToken.None);
            }

            return (payment is null || (await payments.UpdateAsync(payment, CancellationToken.None)).Success) &&
                   (await bills.UpdateAsync(bill, CancellationToken.None)).Success &&
                   (await subscriptions.UpdateAsync(subscription, CancellationToken.None)).Success;
        }, CancellationToken.None);
    }

    /// <summary>
    ///     AF-01, AF-07 (FR-SB-10, FR-EM-07): no method paid the bill. The subscription is PastDue in the period it owes,
    ///     the app is told, and the customer gets the bill's pay link.
    /// </summary>
    private async Task FailAsync(Bill bill)
    {
        var now = clock.GetUtcNow();
        var subscription = bill.Subscription!;
        var email = bill.Customer.Email is null
            ? null
            : outbox.Queue(SubscriptionEmails.PaymentDue(bill, links.Bill(bill.PublicId)));

        var failed = await transactions.RunAsync(async () =>
        {
            subscription.FallPastDue(bill);
            bill.Failed(now);
            await events.RecordAsync(bill.Seller, EventTypes.SubscriptionPastDue,
                AppSubscriptionView.From(subscription), CancellationToken.None);

            return (email is null || (await emails.CreateAsync(email, CancellationToken.None)).Success) &&
                   (await bills.UpdateAsync(bill, CancellationToken.None)).Success &&
                   (await subscriptions.UpdateAsync(subscription, CancellationToken.None)).Success;
        }, CancellationToken.None);

        if (failed && email is not null)
        {
            await outbox.TrySendAsync(email, CancellationToken.None);
        }
    }

    /// <summary>
    ///     Up to <paramref name="count" /> subscription bills' payments still pending that started before
    ///     <paramref name="startedBefore" />, oldest first: their outcome is asked of the company (FR-GW-16).
    /// </summary>
    public Task<List<Payment>> PendingAsync(DateTimeOffset startedBefore, int count,
        CancellationToken cancellationToken) =>
        ReadPayments()
            .Where(x => x.State == PaymentState.Pending && x.CreatedAt <= startedBefore &&
                        (x.Bill.Reason == BillReason.Renewal || x.Bill.Reason == BillReason.Change) &&
                        // UC-30: the customer's bank step is theirs to take, for a day.
                        !(x.Attempt == Payment.CustomerAttempt && x.Bill.PayConfirmationId != null &&
                          x.Bill.PayAttemptKey == x.IdempotencyKey &&
                          x.CreatedAt > clock.GetUtcNow() - BankStepTimeout))
            .OrderBy(x => x.Id).Take(count).ToListAsync(cancellationToken);

    /// <summary>
    ///     AF-03 (FR-GW-16): a pending payment is settled by what its company holds: by its id once the company gave
    ///     one, or under its reference.
    /// </summary>
    /// <returns><see langword="false" /> when the company could not be asked; the next pass asks again.</returns>
    public async Task<bool> SettleAsync(Payment payment, CancellationToken cancellationToken)
    {
        if (payment.State != PaymentState.Pending || payment.PaymentAccount is not { } account ||
            gateways.Gateway(account) is not { } gateway)
        {
            return payment.State != PaymentState.Pending;
        }

        GatewayPayment? found;

        if (payment.CompanyReference is { } id)
        {
            var read = await gateway.GetPaymentAsync(id, CancellationToken.None);

            if (read.Outcome == GatewayOutcomes.Unavailable)
            {
                return false;
            }

            found = read.Value;
        }
        else
        {
            var search = await gateway.FindPaymentAsync(payment.PublicId.ToString(), CancellationToken.None);

            if (search.Outcome != GatewayOutcomes.Succeeded)
            {
                return false;
            }

            found = search.Value;
        }

        await ApplyAsync(payment, found?.State, found?.PaymentId, cancellationToken);

        return true;
    }

    /// <summary>
    ///     FR-GW-13, FR-GW-16: a verified company event about a subscription bill's pending payment.
    /// </summary>
    /// <returns><see langword="null" /> when it names no such payment: a checkout's, or one already settled.</returns>
    public async Task<EventApplication?> ApplyAsync(PaymentAccount account, GatewayEvent @event,
        CancellationToken cancellationToken)
    {
        if (@event.Type is not (GatewayEventTypes.PaymentSucceeded or GatewayEventTypes.PaymentFailed
            or GatewayEventTypes.PaymentNeedsCustomer))
        {
            return null;
        }

        var reference = Guid.TryParse(@event.Reference, out var parsed) ? parsed : (Guid?)null;
        var accountId = account.Id;
        var late = @event.Type == GatewayEventTypes.PaymentSucceeded;
        var payment = await ReadPayments()
            .FirstOrDefaultAsync(x => x.PaymentAccount!.Id == accountId &&
                                      // UC-30: a customer's payment given up at their bank step may still be confirmed.
                                      (x.State == PaymentState.Pending ||
                                       (late && x.Attempt == Payment.CustomerAttempt &&
                                        x.State == PaymentState.Failed &&
                                        x.FailureReason == Payment.AbandonedReason)) &&
                                      (x.Bill.Reason == BillReason.Renewal || x.Bill.Reason == BillReason.Change) &&
                                      (x.CompanyReference == @event.ObjectId || x.PublicId == reference),
                cancellationToken);

        if (payment is null)
        {
            return null;
        }

        await ApplyAsync(payment, @event.Type switch
        {
            GatewayEventTypes.PaymentSucceeded => GatewayPaymentStates.Succeeded,
            GatewayEventTypes.PaymentFailed => GatewayPaymentStates.Failed,
            _ => GatewayPaymentStates.NeedsCustomer
        }, @event.ObjectId, cancellationToken);

        return EventApplication.Applied;
    }

    /// <summary>
    ///     A pending payment's outcome, once known: none found means the company never took it, a company failure; a
    ///     failure lets the next method be charged.
    /// </summary>
    private async Task ApplyAsync(Payment payment, GatewayPaymentStates? state, string? companyReference,
        CancellationToken cancellationToken)
    {
        // UC-28: a change's charge applies or drops the change, and is never retried on another method.
        if (payment.Bill.Reason == BillReason.Change)
        {
            await changes.SettledAsync(payment, state, companyReference);

            return;
        }

        if (payment.ByTheCustomer)
        {
            await SettleCustomerAsync(payment, state, companyReference);

            return;
        }

        switch (state)
        {
            case GatewayPaymentStates.Succeeded:
                await PaidAsync(payment.Bill, payment, companyReference);

                return;

            case GatewayPaymentStates.Pending:
                payment.Reference(companyReference);
                await payments.UpdateAsync(payment, CancellationToken.None);

                return;

            case null:
                await DeclineAsync(payment, PaymentFailureKind.CompanyFailure, null, null);
                break;

            case GatewayPaymentStates.NeedsCustomer:
                await DeclineAsync(payment, PaymentFailureKind.Decline, NeedsCustomerReason, companyReference);
                break;

            default:
                await DeclineAsync(payment, PaymentFailureKind.Decline, null, companyReference);
                break;
        }

        await AdvanceAsync(payment.Bill, payment.Attempt, cancellationToken);
    }

    /// <summary>
    ///     UC-30: the outcome of a payment the customer made themselves. It pays the bill, or fails alone: the
    ///     subscription's methods are never charged after it. One confirmed once the bill was paid another way, or voided,
    ///     is owed back (FR-CK-30).
    /// </summary>
    public async Task SettleCustomerAsync(Payment payment, GatewayPaymentStates? state, string? companyReference)
    {
        var bill = payment.Bill;
        var now = clock.GetUtcNow();

        switch (state)
        {
            case GatewayPaymentStates.Succeeded when bill.State == BillState.Open:
                await PaidAsync(bill, payment, companyReference);

                return;

            case GatewayPaymentStates.Succeeded:
                payment.SucceedLate(companyReference, now);
                await payments.UpdateAsync(payment, CancellationToken.None);

                return;

            case GatewayPaymentStates.Pending:
            case GatewayPaymentStates.NeedsCustomer when bill.AtBankStep(payment) &&
                                                         now - payment.CreatedAt < BankStepTimeout:
                payment.Reference(companyReference);
                await payments.UpdateAsync(payment, CancellationToken.None);

                return;

            case GatewayPaymentStates.NeedsCustomer:
                await DeclineAsync(payment, PaymentFailureKind.Decline, Payment.AbandonedReason, companyReference);

                return;

            case null:
                await DeclineAsync(payment, PaymentFailureKind.CompanyFailure, null, null);

                return;

            default:
                await DeclineAsync(payment, PaymentFailureKind.Decline, null, companyReference);

                return;
        }
    }

    /// <summary>UC-26 AF-04: canceled at the end of its period, its open bills voided; the app and the customer are told.</summary>
    public Task EndAsync(Subscription subscription, CancellationToken cancellationToken) =>
        subscription.DueToEnd(clock.GetUtcNow()) ? CancelNowAsync(subscription, cancellationToken) : Task.CompletedTask;

    /// <summary>UC-27 step 6 (FR-SB-15): a subscription still suspended at the end of the seller's suspension period.</summary>
    public Task EndSuspendedAsync(Subscription subscription, CancellationToken cancellationToken) =>
        subscription.DueToCancelAfterSuspension(clock.GetUtcNow())
            ? CancelNowAsync(subscription, cancellationToken)
            : Task.CompletedTask;

    /// <summary>
    ///     The subscription becomes Canceled and its open bills are voided; the app gets <c>subscription.canceled</c>
    ///     and the customer an email (FR-EM-08). UC-29 step 3 and UC-33 step 4 cancel at once through here too.
    /// </summary>
    /// <returns>
    ///     <see langword="false" /> when a payment of an open bill is still being settled, and the subscription waits
    ///     for it, or when nothing could be saved.
    /// </returns>
    public async Task<bool> CancelNowAsync(Subscription subscription, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var subscriptionId = subscription.Id;
        var open = await bills.Query()
            .Where(x => x.Subscription!.Id == subscriptionId && x.State == BillState.Open)
            .ToListAsync(cancellationToken);
        var openIds = open.Select(x => x.Id).ToList();

        // A charge whose outcome is unknown may have taken the money: the end waits for it (FR-GW-16).
        if (await payments.Query().AnyAsync(x => openIds.Contains(x.Bill.Id) && x.State == PaymentState.Pending,
                cancellationToken))
        {
            return false;
        }

        var email = subscription.Customer.Email is null ? null : outbox.Queue(SubscriptionEmails.Canceled(subscription));

        var ended = await transactions.RunAsync(async () =>
        {
            subscription.Cancel(now);

            foreach (var bill in open)
            {
                bill.Void();

                if (!(await bills.UpdateAsync(bill, CancellationToken.None)).Success)
                {
                    return false;
                }
            }

            await events.RecordAsync(subscription.Seller, EventTypes.SubscriptionCanceled,
                AppSubscriptionView.From(subscription), CancellationToken.None);

            return (email is null || (await emails.CreateAsync(email, CancellationToken.None)).Success) &&
                   (await subscriptions.UpdateAsync(subscription, CancellationToken.None)).Success;
        }, CancellationToken.None);

        if (ended && email is not null)
        {
            await outbox.TrySendAsync(email, CancellationToken.None);
        }

        return ended;
    }

    /// <summary>
    ///     Up to <paramref name="count" /> past-due subscriptions' renewal bills whose next retry is due and whose last
    ///     charge is settled, of active sellers (UC-27 step 2, AF-05).
    /// </summary>
    public Task<List<Bill>> RetriesDueAsync(DateTimeOffset now, int count, CancellationToken cancellationToken)
    {
        var pending = payments.Query().Where(x => x.State == PaymentState.Pending);

        return ReadBills()
            .Where(x => x.State == BillState.Open && x.Reason == BillReason.Renewal && x.NextRetryAt <= now &&
                        x.Subscription!.State == SubscriptionState.PastDue &&
                        x.Seller.State == SellerState.Active &&
                        !pending.Any(payment => payment.Bill.Id == x.Id))
            .OrderBy(x => x.Id).Take(count).ToListAsync(cancellationToken);
    }

    /// <summary>
    ///     UC-27 step 2 (FR-SB-11): a retry charges the default and then the backup method again, under the retry's
    ///     number; a decline or a company failure is told apart in each payment (FR-GW-14, AF-02).
    /// </summary>
    public async Task RetryAsync(Bill bill, CancellationToken cancellationToken)
    {
        if (bill.NextRetryAt is not { } due || due > clock.GetUtcNow() || bill.State != BillState.Open)
        {
            return;
        }

        var attempt = bill.StartRetry();

        if ((await bills.UpdateAsync(bill, CancellationToken.None)).Success)
        {
            await AdvanceAsync(bill, attempt, cancellationToken);
        }
    }

    /// <summary>
    ///     Up to <paramref name="count" /> past-due subscriptions' renewal bills unpaid 14 days after their due date, of
    ///     active sellers (UC-27 step 5, AF-05).
    /// </summary>
    public Task<List<Bill>> SuspensionsDueAsync(DateTimeOffset now, int count, CancellationToken cancellationToken)
    {
        var dueBy = now - Subscription.SuspendAfter;

        return ReadBills()
            .Where(x => x.State == BillState.Open && x.Reason == BillReason.Renewal && x.DueAt <= dueBy &&
                        x.Subscription!.State == SubscriptionState.PastDue && x.Seller.State == SellerState.Active)
            .OrderBy(x => x.Id).Take(count).ToListAsync(cancellationToken);
    }

    /// <summary>
    ///     UC-27 step 5 (FR-SB-14, FR-EM-08): suspended for the seller's suspension period; the app gets
    ///     <c>subscription.suspended</c> and the customer an email with the bill's pay link.
    /// </summary>
    public async Task SuspendAsync(Bill bill, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var subscription = bill.Subscription!;

        if (bill.State != BillState.Open || !subscription.DueForSuspension(bill.DueAt, now))
        {
            return;
        }

        subscription.Suspend(now, bill.Seller.SuspensionDays);
        var email = bill.Customer.Email is null
            ? null
            : outbox.Queue(SubscriptionEmails.Suspended(bill, links.Bill(bill.PublicId)));

        var suspended = await transactions.RunAsync(async () =>
        {
            await events.RecordAsync(bill.Seller, EventTypes.SubscriptionSuspended,
                AppSubscriptionView.From(subscription), CancellationToken.None);

            return (email is null || (await emails.CreateAsync(email, CancellationToken.None)).Success) &&
                   (await subscriptions.UpdateAsync(subscription, CancellationToken.None)).Success;
        }, cancellationToken);

        if (suspended && email is not null)
        {
            await outbox.TrySendAsync(email, CancellationToken.None);
        }
    }

    /// <summary>FR-SB-08: the yearly renewal's reminder, seven days ahead, once.</summary>
    public async Task RemindAsync(Subscription subscription, CancellationToken cancellationToken)
    {
        if (!subscription.DueForRenewalReminder(clock.GetUtcNow()) || subscription.NextTotal() is not { } total)
        {
            return;
        }

        subscription.RemindRenewal();
        var email = subscription.Customer.Email is null
            ? null
            : outbox.Queue(SubscriptionEmails.RenewalReminder(subscription, total));

        var reminded = await transactions.RunAsync(async () =>
            (email is null || (await emails.CreateAsync(email, CancellationToken.None)).Success) &&
            (await subscriptions.UpdateAsync(subscription, CancellationToken.None)).Success, cancellationToken);

        if (reminded && email is not null)
        {
            await outbox.TrySendAsync(email, CancellationToken.None);
        }
    }

    /// <summary>FR-SB-09: the <c>subscription.trial_ending</c> event, three days before the trial ends, once.</summary>
    public async Task AnnounceTrialEndingAsync(Subscription subscription, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();

        if (!subscription.DueForTrialEndingNotice(now))
        {
            return;
        }

        await transactions.RunAsync(async () =>
        {
            subscription.AnnounceTrialEnding(now);
            await events.RecordAsync(subscription.Seller, EventTypes.SubscriptionTrialEnding,
                AppSubscriptionView.From(subscription), CancellationToken.None);

            return (await subscriptions.UpdateAsync(subscription, CancellationToken.None)).Success;
        }, cancellationToken);
    }

    private IQueryable<Subscription> Read() => subscriptions.Query()
        .Include(x => x.Seller)
        .Include(x => x.Customer)
        .Include(x => x.Price).ThenInclude(x => x.Product)
        .Include(x => x.ScheduledPrice).ThenInclude(x => x!.Product)
        .Include(x => x.Coupon)
        .Include(x => x.DefaultMethod).ThenInclude(x => x!.PaymentAccount)
        .Include(x => x.BackupMethod).ThenInclude(x => x!.PaymentAccount);

    /// <summary>Bills with what charging and settling them needs.</summary>
    public IQueryable<Bill> ReadBills() => bills.Query()
        .Include(x => x.PayAccount)
        .Include(x => x.Seller)
        .Include(x => x.Customer)
        .Include(x => x.Lines)
        .Include(x => x.Subscription!).ThenInclude(x => x.Price).ThenInclude(x => x.Product)
        .Include(x => x.Subscription!).ThenInclude(x => x.Customer)
        .Include(x => x.Subscription!).ThenInclude(x => x.Coupon)
        .Include(x => x.Subscription!).ThenInclude(x => x.DefaultMethod).ThenInclude(x => x!.PaymentAccount)
        .Include(x => x.Subscription!).ThenInclude(x => x.BackupMethod).ThenInclude(x => x!.PaymentAccount);

    private IQueryable<Payment> ReadPayments() => payments.Query()
        .Include(x => x.PaymentAccount)
        .Include(x => x.PaymentMethod)
        .Include(x => x.Bill).ThenInclude(x => x.Seller)
        .Include(x => x.Bill).ThenInclude(x => x.Customer)
        .Include(x => x.Bill).ThenInclude(x => x.Lines)
        .Include(x => x.Bill).ThenInclude(x => x.ChangePrice)
        .Include(x => x.Bill).ThenInclude(x => x.Subscription!).ThenInclude(x => x.Seller)
        .Include(x => x.Bill).ThenInclude(x => x.Subscription!).ThenInclude(x => x.ScheduledPrice)
        .Include(x => x.Bill).ThenInclude(x => x.Subscription!).ThenInclude(x => x.Price).ThenInclude(x => x.Product)
        .Include(x => x.Bill).ThenInclude(x => x.Subscription!).ThenInclude(x => x.Customer)
        .Include(x => x.Bill).ThenInclude(x => x.Subscription!).ThenInclude(x => x.Coupon)
        .Include(x => x.Bill).ThenInclude(x => x.Subscription!).ThenInclude(x => x.DefaultMethod)
        .ThenInclude(x => x!.PaymentAccount)
        .Include(x => x.Bill).ThenInclude(x => x.Subscription!).ThenInclude(x => x.BackupMethod)
        .ThenInclude(x => x!.PaymentAccount);
}
