using ArturRios.Data.Relational.Core.Entities;
using ArturRios.Moneta.Domain.Enums;

namespace ArturRios.Moneta.Domain.Entities;

/// <summary>A customer's subscription to a plan's price (System Requirements Document §4.10).</summary>
public class Subscription : Entity<long>
{
    public Guid PublicId { get; init; } = Guid.NewGuid();

    public long SellerId { get; init; }

    public Seller Seller { get; init; } = null!;

    public long CustomerId { get; init; }

    public Customer Customer { get; init; } = null!;

    public long PriceId { get; private set; }

    public Price Price { get; private set; } = null!;

    public int Quantity { get; private set; }

    public long? CouponId { get; private set; }

    public Coupon? Coupon { get; private set; }

    /// <summary>The bills a repeating or once coupon still discounts; <see langword="null" /> for none or forever.</summary>
    public int? CouponPeriodsLeft { get; private set; }

    public string Currency { get; init; } = string.Empty;

    public SubscriptionState State { get; private set; }

    /// <summary>The day each period starts on (FR-SB-02).</summary>
    public int AnchorDay { get; private set; }

    public DateTimeOffset CurrentPeriodStart { get; private set; }

    public DateTimeOffset CurrentPeriodEnd { get; private set; }

    public DateTimeOffset? TrialEnd { get; private set; }

    public bool CancelAtPeriodEnd { get; private set; }

    public DateTimeOffset? CanceledAt { get; private set; }

    public DateTimeOffset? SuspendedAt { get; private set; }

    public DateTimeOffset? SuspensionEndsAt { get; private set; }

    public long? DefaultMethodId { get; private set; }

    public PaymentMethod? DefaultMethod { get; private set; }

    public long? BackupMethodId { get; private set; }

    public PaymentMethod? BackupMethod { get; private set; }

    public bool PaysByPixEachPeriod { get; init; }

    public long? ScheduledPriceId { get; private set; }

    public int? ScheduledQuantity { get; private set; }

    public long IntegrationId { get; init; }

    public Integration Integration { get; init; } = null!;

    /// <summary>Copied from the checkout (FR-CK-35).</summary>
    public string Metadata { get; init; } = "{}";

    public DateTimeOffset CreatedAt { get; init; }

    /// <summary>Only Trialing, Active and PastDue give access (FR-SB-01).</summary>
    public bool GivesAccess => State is SubscriptionState.Trialing or SubscriptionState.Active or SubscriptionState.PastDue;

    /// <summary>The first paid period, starting <paramref name="now" />: a month or a year, a short month ending on its last day.</summary>
    public static (DateTimeOffset Start, DateTimeOffset End) FirstPeriod(Price price, DateTimeOffset now) =>
        (now, price.Interval == PriceInterval.Yearly ? now.AddYears(1) : now.AddMonths(1));

    /// <summary>
    ///     UC-20 step 11 (FR-CK-23, FR-CK-25): the subscription a paid checkout creates, with the card as its default
    ///     method. In a trial it is Trialing until the trial ends, the trial is recorded on the customer, and the coupon's
    ///     periods are all still to come; otherwise it is Active and the first bill used one of them.
    /// </summary>
    public static Subscription Start(Checkout checkout, Customer customer, PaymentMethod? method, bool trial,
        DateTimeOffset now)
    {
        var price = checkout.Price;
        var (start, end) = trial ? (now, now.AddDays(price.TrialDays ?? 0)) : FirstPeriod(price, now);

        if (trial)
        {
            customer.RecordTrial(price.Product.Id);
        }

        var coupon = checkout.Coupon;
        int? periodsLeft = coupon?.Duration switch
        {
            CouponDuration.Once => trial ? 1 : 0,
            CouponDuration.Repeating => (coupon.DurationPeriods ?? 0) - (trial ? 0 : 1),
            _ => null
        };

        return new Subscription
        {
            Seller = checkout.Seller,
            Customer = customer,
            Price = price,
            Quantity = checkout.Quantity,
            Coupon = coupon,
            CouponPeriodsLeft = periodsLeft,
            Currency = checkout.Currency!,
            State = trial ? SubscriptionState.Trialing : SubscriptionState.Active,
            AnchorDay = (trial ? end : start).Day,
            CurrentPeriodStart = start,
            CurrentPeriodEnd = end,
            TrialEnd = trial ? end : null,
            DefaultMethod = method,
            Integration = checkout.Integration,
            Metadata = checkout.Metadata,
            CreatedAt = now
        };
    }
}
