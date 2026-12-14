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

    public void MarkPaid(DateTimeOffset now)
    {
        State = BillState.Paid;
        PaidAt = now;
    }

    /// <summary>A checkout's bill whose attempt failed, replaced by the next attempt's.</summary>
    public void Void() => State = BillState.Void;

    public void BelongTo(Subscription subscription) => Subscription = subscription;
}
