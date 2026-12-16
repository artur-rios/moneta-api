using ArturRios.Data.Relational.Core.Entities;
using ArturRios.Moneta.Domain.Enums;

namespace ArturRios.Moneta.Domain.Entities;

/// <summary>A line of a bill: the price, a proration or a discount, negative for a discount (§4.11).</summary>
public class BillLine : Entity<long>
{
    public long BillId { get; init; }

    public string Description { get; init; } = string.Empty;

    public int Quantity { get; init; }

    public long Amount { get; init; }
}

/// <summary>What a customer owes for a checkout or a period (System Requirements Document §4.11).</summary>
public class Bill : Entity<long>
{
    public Guid PublicId { get; init; } = Guid.NewGuid();

    public long SellerId { get; init; }

    public Seller Seller { get; init; } = null!;

    public long CustomerId { get; init; }

    public Customer Customer { get; init; } = null!;

    public long? SubscriptionId { get; private set; }

    public Subscription? Subscription { get; private set; }

    public BillReason Reason { get; init; }

    public string Currency { get; init; } = string.Empty;

    /// <summary>Never below 0, in minor units (FR-CP-05).</summary>
    public long Total { get; init; }

    public DateTimeOffset DueAt { get; init; }

    public BillState State { get; private set; }

    public DateTimeOffset? PaidAt { get; private set; }

    public DateTimeOffset? PeriodStart { get; init; }

    public DateTimeOffset? PeriodEnd { get; init; }

    public List<BillLine> Lines { get; init; } = [];

    /// <summary>UC-28: for a <see cref="BillReason.Change" /> bill, the price it pays for.</summary>
    public long? ChangePriceId { get; init; }

    public Price? ChangePrice { get; init; }

    /// <summary>UC-28: for a <see cref="BillReason.Change" /> bill, the quantity it pays for.</summary>
    public int? ChangeQuantity { get; init; }

    /// <summary>UC-28: the change starts a new period, from <see cref="PeriodStart" /> to <see cref="PeriodEnd" />.</summary>
    public bool ChangeStartsPeriod { get; init; }

    /// <summary>How many times a subscription's bill was charged on its methods: the renewal, then each retry (FR-SB-11).</summary>
    public int Attempts { get; private set; }

    /// <summary>When the scheduler retries an unpaid subscription bill next (FR-SB-11); none after the last retry.</summary>
    public DateTimeOffset? NextRetryAt { get; private set; }

    /// <summary>UC-30: the account the customer's current card attempt is at (FR-CK-10).</summary>
    public long? PayAccountId { get; private set; }

    public PaymentAccount? PayAccount { get; private set; }

    /// <summary>UC-30: the customer's current attempt's idempotency key, sent to the company (FR-GW-06).</summary>
    public Guid? PayAttemptKey { get; private set; }

    /// <summary>UC-30: the current attempt's confirmation, while the customer's bank asks them (FR-GW-17).</summary>
    public string? PayConfirmationId { get; private set; }

    /// <summary>UC-30 AF-04: the accounts that failed this bill's card attempts without acting.</summary>
    public List<long> PayFailedAccountIds { get; private set; } = [];

    /// <summary>
    ///     UC-30: a renewal bill still Open whose subscription is PastDue or Suspended, which the customer pays
    ///     themselves (FR-SB-17).
    /// </summary>
    public bool PayableByCustomer => State == BillState.Open && Reason == BillReason.Renewal &&
                                     Subscription is { State: SubscriptionState.PastDue or SubscriptionState.Suspended };

    /// <summary>FR-SB-11: the retries, after the due date: 1, 3 and 7 days.</summary>
    public static readonly TimeSpan[] RetryDelays = [TimeSpan.FromDays(1), TimeSpan.FromDays(3), TimeSpan.FromDays(7)];

    /// <summary>
    ///     The bill a checkout's payment pays (FR-CK-24): the price times the quantity and, with a coupon, its discount;
    ///     for a plan, its first period.
    /// </summary>
    public static Bill ForCheckout(Checkout checkout, Customer customer, DateTimeOffset now)
    {
        var totals = checkout.Totals ?? throw new InvalidOperationException("The checkout has no currency yet.");
        var plan = checkout.Price.Product.Kind == ProductKind.Plan;
        (DateTimeOffset Start, DateTimeOffset End)? period = plan ? Subscription.FirstPeriod(checkout.Price, now) : null;
        List<BillLine> lines =
            [new BillLine { Description = checkout.Price.Product.Name, Quantity = checkout.Quantity, Amount = totals.Subtotal }];

        if (totals.Discount > 0)
        {
            lines.Add(new BillLine { Description = checkout.Coupon!.Code, Quantity = 1, Amount = -totals.Discount });
        }

        return new Bill
        {
            Seller = checkout.Seller,
            Customer = customer,
            Reason = plan ? BillReason.Checkout : BillReason.OneOff,
            Currency = checkout.Currency!,
            Total = totals.Total,
            DueAt = now,
            State = BillState.Open,
            PeriodStart = period?.Start,
            PeriodEnd = period?.End,
            Lines = lines
        };
    }

    /// <summary>
    ///     UC-26 step 2: a subscription's next period, due when it starts: the price times the quantity and, while the
    ///     coupon lasts, its discount.
    /// </summary>
    public static Bill ForRenewal(Subscription subscription, CheckoutTotals totals, Coupon? coupon,
        DateTimeOffset periodStart, DateTimeOffset periodEnd)
    {
        List<BillLine> lines =
            [new BillLine { Description = subscription.Price.Product.Name, Quantity = subscription.Quantity, Amount = totals.Subtotal }];

        if (totals.Discount > 0)
        {
            lines.Add(new BillLine { Description = coupon!.Code, Quantity = 1, Amount = -totals.Discount });
        }

        return new Bill
        {
            Seller = subscription.Seller,
            Customer = subscription.Customer,
            Subscription = subscription,
            Reason = BillReason.Renewal,
            Currency = subscription.Currency,
            Total = totals.Total,
            DueAt = periodStart,
            State = BillState.Open,
            PeriodStart = periodStart,
            PeriodEnd = periodEnd,
            Lines = lines
        };
    }

    /// <summary>
    ///     UC-28 step 3: the bill of a change that applies at once, due now. It names the terms it pays for, so a payment
    ///     confirmed later still applies them.
    /// </summary>
    public static Bill ForChange(Subscription subscription, PlanChange change, DateTimeOffset now) => new()
    {
        Seller = subscription.Seller,
        Customer = subscription.Customer,
        Subscription = subscription,
        Reason = BillReason.Change,
        Currency = subscription.Currency,
        Total = change.Total,
        DueAt = now,
        State = BillState.Open,
        PeriodStart = change.PeriodStart ?? now,
        PeriodEnd = change.PeriodEnd ?? subscription.CurrentPeriodEnd,
        Lines = [.. change.Lines],
        ChangePrice = change.Price,
        ChangePriceId = change.Price.Id,
        ChangeQuantity = change.Quantity,
        ChangeStartsPeriod = change.StartsNewPeriod
    };

    /// <summary>Its receipt, once paid and issued one (UC-36).</summary>
    public Receipt? Receipt { get; set; }

    public void MarkPaid(DateTimeOffset now)
    {
        State = BillState.Paid;
        PaidAt = now;
        NextRetryAt = null;
    }

    /// <summary>UC-27 step 1 (BR-34): the renewal's charge failed; the first retry is due a day after the failure.</summary>
    public void Failed(DateTimeOffset now)
    {
        Attempts = 1;
        NextRetryAt = now + RetryDelays[0];
    }

    /// <summary>UC-27 step 2: a retry starts; the next one is set, 3 and 7 days after the first failure, or none after the last.</summary>
    /// <returns>The attempt's number, 2 for the first retry.</returns>
    public int StartRetry()
    {
        if (NextRetryAt is not { } next)
        {
            throw new InvalidOperationException("The bill has no retry left.");
        }

        var firstFailure = next - RetryDelays[Attempts - 1];
        Attempts++;
        NextRetryAt = Attempts <= RetryDelays.Length ? firstFailure + RetryDelays[Attempts - 1] : null;

        return Attempts;
    }

    public void Void()
    {
        State = BillState.Void;
        NextRetryAt = null;
    }

    public void BelongTo(Subscription subscription) => Subscription = subscription;

    /// <summary>UC-30: a card attempt starts at <paramref name="account" /> under <paramref name="key" />.</summary>
    public void StartPayAttempt(PaymentAccount account, Guid key)
    {
        PayAccount = account;
        PayAccountId = account.Id;
        PayAttemptKey = key;
        PayConfirmationId = null;
    }

    /// <summary>UC-30: the customer's bank asks them to confirm the current attempt.</summary>
    public void AwaitPayConfirmation(string confirmationId) => PayConfirmationId = confirmationId;

    /// <summary>Whether <paramref name="payment" /> is the current attempt, waiting for the customer's bank step.</summary>
    public bool AtBankStep(Payment payment) =>
        PayConfirmationId is not null && payment.IdempotencyKey == PayAttemptKey;

    public bool PayFailedAt(PaymentAccount account) => PayFailedAccountIds.Contains(account.Id);

    /// <summary>AF-04: <paramref name="account" /> failed without acting; the next attempt goes to the next account.</summary>
    public void PayAccountFailed(PaymentAccount account)
    {
        if (!PayFailedAt(account))
        {
            PayFailedAccountIds = [.. PayFailedAccountIds, account.Id];
        }
    }

    /// <summary>The current attempt is over: the card fields are loaded again before the next.</summary>
    public void ReleasePayAttempt()
    {
        PayAccount = null;
        PayAccountId = null;
        PayAttemptKey = null;
        PayConfirmationId = null;
    }
}
