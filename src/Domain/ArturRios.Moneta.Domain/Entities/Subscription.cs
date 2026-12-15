using System.Text.Json;
using ArturRios.Data.Relational.Core.Entities;
using ArturRios.Moneta.Domain.Enums;

namespace ArturRios.Moneta.Domain.Entities;

/// <summary>A customer's subscription to a plan's price (System Requirements Document §4.10).</summary>
public class Subscription : Entity<long>
{
    private static readonly JsonSerializerOptions s_history = new(JsonSerializerDefaults.Web);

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

    /// <summary>The price a decrease scheduled for the next renewal moves to (FR-SB-23).</summary>
    public Price? ScheduledPrice { get; private set; }

    public int? ScheduledQuantity { get; private set; }

    /// <summary>The period end a yearly renewal reminder was sent for (FR-SB-08), so it is sent once.</summary>
    public DateTimeOffset? RenewalRemindedFor { get; private set; }

    /// <summary>When the <c>subscription.trial_ending</c> event was created (FR-SB-09), so it is created once.</summary>
    public DateTimeOffset? TrialEndingAnnouncedAt { get; private set; }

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
    ///     FR-SB-02: the end of a period starting <paramref name="start" />, a month or a year later on the start day,
    ///     or on the last day of a month that lacks it, at the start's time of day.
    /// </summary>
    public static DateTimeOffset PeriodEnd(DateTimeOffset start, PriceInterval? interval, int anchorDay)
    {
        var month = new DateTime(start.Year, start.Month, 1).AddMonths(interval == PriceInterval.Yearly ? 12 : 1);
        var day = Math.Min(anchorDay, DateTime.DaysInMonth(month.Year, month.Month));

        return new DateTimeOffset(month.Year, month.Month, day, 0, 0, 0, start.Offset) + start.TimeOfDay;
    }

    /// <summary>UC-26 step 2: its period, or trial, has ended and it is neither ending nor already past due.</summary>
    public bool DueForRenewal(DateTimeOffset now) =>
        State is SubscriptionState.Trialing or SubscriptionState.Active && !CancelAtPeriodEnd &&
        now >= CurrentPeriodEnd;

    /// <summary>UC-26 AF-04: it was set to cancel at the end of the period, which has come.</summary>
    public bool DueToEnd(DateTimeOffset now) => CancelAtPeriodEnd && GivesAccess && now >= CurrentPeriodEnd;

    /// <summary>FR-SB-08: seven days before a yearly renewal that will happen, once for that renewal.</summary>
    public bool DueForRenewalReminder(DateTimeOffset now) =>
        State == SubscriptionState.Active && !CancelAtPeriodEnd && Price.Interval == PriceInterval.Yearly &&
        now >= CurrentPeriodEnd.AddDays(-7) && now < CurrentPeriodEnd && RenewalRemindedFor != CurrentPeriodEnd;

    /// <summary>FR-SB-09: three days before the trial ends, once.</summary>
    public bool DueForTrialEndingNotice(DateTimeOffset now) =>
        State == SubscriptionState.Trialing && TrialEnd is { } end && now >= end.AddDays(-3) &&
        TrialEndingAnnouncedAt is null;

    public void RemindRenewal() => RenewalRemindedFor = CurrentPeriodEnd;

    public void AnnounceTrialEnding(DateTimeOffset now) => TrialEndingAnnouncedAt = now;

    /// <summary>FR-PM-05: the method charged first and the one charged second, never the same.</summary>
    public void UseMethods(PaymentMethod? defaultMethod, PaymentMethod? backupMethod)
    {
        if (defaultMethod is not null && ReferenceEquals(defaultMethod, backupMethod))
        {
            throw new ArgumentException("The backup method must differ from the default.", nameof(backupMethod));
        }

        DefaultMethod = defaultMethod;
        DefaultMethodId = defaultMethod?.Id;
        BackupMethod = backupMethod;
        BackupMethodId = backupMethod?.Id;
    }

    /// <summary>
    ///     FR-PA-12 (UC-32 step 3, AF-01): <paramref name="method" /> is no longer charged. As the default, the backup takes
    ///     its place when it can still be charged; without one, the subscription has no method and its bills are emailed
    ///     to be paid. As the backup, it is simply cleared.
    /// </summary>
    /// <param name="method">Compared by its key; the backup is read with its account loaded.</param>
    /// <returns>Whether the subscription used it.</returns>
    public bool DropMethod(PaymentMethod method)
    {
        if (DefaultMethodId == method.Id)
        {
            UseMethods(BackupMethod is { Usable: true } backup ? backup : null, null);

            return true;
        }

        if (BackupMethodId == method.Id)
        {
            UseMethods(DefaultMethod, null);

            return true;
        }

        return false;
    }

    /// <summary>Its terms, for the seller's change history (FR-RP-04).</summary>
    public string HistoryJson() => JsonSerializer.Serialize(new
    {
        state = State.ToString(),
        price = Price.PublicId,
        quantity = Quantity,
        scheduledPrice = ScheduledPrice?.PublicId,
        scheduledQuantity = ScheduledQuantity,
        coupon = Coupon?.Code,
        cancelAtPeriodEnd = CancelAtPeriodEnd
    }, s_history);

    /// <summary>
    ///     A member's change in the seller's change history (FR-RP-04): its terms <paramref name="before" /> and now, and
    ///     the bill the change charged, if any (UC-28 AF-05: a change waiting for that payment applies once it is paid).
    /// </summary>
    public void Record(Guid actor, string before, Guid? bill, DateTimeOffset now)
    {
        var after = HistoryJson();

        if (bill is not null)
        {
            var terms = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(after)!;
            terms["bill"] = JsonSerializer.SerializeToElement(bill);
            after = JsonSerializer.Serialize(terms, s_history);
        }

        Seller.Changes.Add(new ChangeEntry
        {
            Seller = Seller,
            Actor = actor,
            RecordKind = ChangeRecordKind.Subscription,
            RecordId = PublicId,
            Before = before,
            After = after,
            At = now
        });
    }

    /// <summary>FR-SB-26: set or clear the cancellation at the end of the period.</summary>
    public void SetCancelAtPeriodEnd(bool cancel) => CancelAtPeriodEnd = cancel;

    /// <summary>FR-SB-23: a decrease waits for the next renewal; a <see langword="null" /> leaves that term as it is.</summary>
    public void ScheduleChange(Price? price, int? quantity)
    {
        ScheduledPrice = price;
        ScheduledPriceId = price?.Id;
        ScheduledQuantity = quantity;
    }

    /// <summary>
    ///     UC-26 step 2 (FR-SB-03, FR-CP-05): the next period's bill, at the terms scheduled for it (AF-05), less the
    ///     coupon while it lasts (AF-06). A coupon whose periods are used up leaves the subscription.
    /// </summary>
    public Bill BillNextPeriod()
    {
        if (ScheduledPrice is { } scheduled)
        {
            Price = scheduled;
            PriceId = scheduled.Id;
        }

        Quantity = ScheduledQuantity ?? Quantity;
        ScheduleChange(null, null);

        Coupon? discount = null;

        if (Coupon is not null)
        {
            if (CouponPeriodsLeft is null or > 0)
            {
                discount = Coupon;
                CouponPeriodsLeft--;
            }

            if (CouponPeriodsLeft == 0)
            {
                Coupon = null;
                CouponId = null;
                CouponPeriodsLeft = null;
            }
        }

        var totals = CheckoutTotals.For(Price, Quantity, discount, Currency) ??
                     throw new InvalidOperationException($"The price has no amount in {Currency}.");
        var start = CurrentPeriodEnd;

        return Bill.ForRenewal(this, totals, discount, start, PeriodEnd(start, Price.Interval, AnchorDay));
    }

    /// <summary>What the next renewal will bill, at the terms scheduled for it and with the coupon if it still lasts.</summary>
    /// <summary>
    ///     UC-28 steps 3 and 5 (BR-37, FR-SB-20, FR-SB-21, FR-SB-23, FR-SB-24): what moving to <paramref name="price" />
    ///     and <paramref name="quantity" /> at <paramref name="now" /> means. In a trial every change applies at once and
    ///     bills nothing. A move to a longer interval starts a new period now, billed in full less what is unused of the
    ///     current one; one to a shorter interval waits for the renewal. Otherwise the price of a period decides: a higher
    ///     one applies at once and bills the difference for the rest of the period, a lower or equal one waits. Only a
    ///     percentage coupon takes its share of what is billed, and it uses up none of its periods.
    /// </summary>
    public PlanChange PlanChange(Price price, int quantity, DateTimeOffset now)
    {
        if (price.PublicId == Price.PublicId && quantity == Quantity)
        {
            return new PlanChange(PlanChangeTiming.Unchanged, price, quantity, [], false, null, null);
        }

        if (State == SubscriptionState.Trialing)
        {
            return new PlanChange(PlanChangeTiming.AtOnce, price, quantity, [], false, null, null);
        }

        var current = CheckoutTotals.For(Price, Quantity, null, Currency)!.Subtotal;
        var next = CheckoutTotals.For(price, quantity, null, Currency)?.Subtotal ??
                   throw new InvalidOperationException($"The price has no amount in {Currency}.");
        var percentOff = Coupon?.PercentOff;
        var unused = UnusedShare(now);

        if (Months(price.Interval) > Months(Price.Interval))
        {
            var discount = PercentOf(next, percentOff);
            var paid = CheckoutTotals.For(Price, Quantity, Coupon, Currency)!.Total;
            var credit = Math.Min((long)Math.Round(paid * unused, MidpointRounding.AwayFromZero), next - discount);
            var periodEnd = PeriodEnd(now, price.Interval, now.Day);

            return new PlanChange(PlanChangeTiming.AtOnce, price, quantity,
            [
                new BillLine { Description = price.Product.Name, Quantity = quantity, Amount = next },
                .. Discounted(discount),
                .. credit > 0 ? [new BillLine { Description = "Unused time", Quantity = 1, Amount = -credit }] : Array.Empty<BillLine>()
            ], true, now, periodEnd);
        }

        if (Months(price.Interval) < Months(Price.Interval) || next <= current)
        {
            return new PlanChange(PlanChangeTiming.AtRenewal, price, quantity, [], false, null, null);
        }

        var prorated = (long)Math.Round((next - current) * unused, MidpointRounding.AwayFromZero);

        return new PlanChange(PlanChangeTiming.AtOnce, price, quantity,
        [
            new BillLine { Description = $"{price.Product.Name}, prorated", Quantity = quantity, Amount = prorated },
            .. Discounted(PercentOf(prorated, percentOff))
        ], false, now, CurrentPeriodEnd);
    }

    private BillLine[] Discounted(long discount) =>
        discount > 0 ? [new BillLine { Description = Coupon!.Code, Quantity = 1, Amount = -discount }] : [];

    private static long PercentOf(long amount, decimal? percent) =>
        percent is { } off ? (long)Math.Round(amount * off / 100m, MidpointRounding.AwayFromZero) : 0;

    private static int Months(PriceInterval? interval) => interval == PriceInterval.Yearly ? 12 : 1;

    /// <summary>The share of the current period still ahead at <paramref name="now" />, from 0 to 1.</summary>
    private decimal UnusedShare(DateTimeOffset now)
    {
        var length = (CurrentPeriodEnd - CurrentPeriodStart).Ticks;
        var left = Math.Clamp((CurrentPeriodEnd - now).Ticks, 0, length);

        return length <= 0 ? 0 : (decimal)left / length;
    }

    /// <summary>
    ///     Takes a change worked out by <see cref="PlanChange" />: one that applies at once replaces the terms, and the
    ///     period too when it starts a new one; one for the renewal is scheduled; either replaces what was scheduled.
    /// </summary>
    public void ApplyChange(PlanChange change)
    {
        switch (change.Timing)
        {
            case PlanChangeTiming.AtOnce:
                Take(change.Price, change.Quantity, change.StartsNewPeriod ? change.PeriodStart : null,
                    change.PeriodEnd);
                break;
            case PlanChangeTiming.AtRenewal:
                ScheduleChange(change.Price.PublicId == Price.PublicId ? null : change.Price,
                    change.Quantity == Quantity ? null : change.Quantity);
                break;
            default:
                ScheduleChange(null, null);
                break;
        }
    }

    /// <summary>A change bill, once paid: the subscription takes the terms it was billed for.</summary>
    public void ApplyChange(Bill bill) => Take(bill.ChangePrice!, bill.ChangeQuantity!.Value,
        bill.ChangeStartsPeriod ? bill.PeriodStart : null, bill.PeriodEnd);

    private void Take(Price price, int quantity, DateTimeOffset? periodStart, DateTimeOffset? periodEnd)
    {
        Price = price;
        PriceId = price.Id;
        Quantity = quantity;
        ScheduleChange(null, null);

        if (periodStart is { } start)
        {
            AnchorDay = start.Day;
            CurrentPeriodStart = start;
            CurrentPeriodEnd = periodEnd!.Value;
        }
    }

    /// <summary>
    ///     FR-CP-07: sets the subscription's one coupon, replacing any other, from its next bill on and for its periods;
    ///     it counts as a use. <see langword="null" /> removes it.
    /// </summary>
    public void SetCoupon(Coupon? coupon)
    {
        Coupon = coupon;
        CouponId = coupon?.Id;
        CouponPeriodsLeft = coupon?.Duration switch
        {
            CouponDuration.Once => 1,
            CouponDuration.Repeating => coupon.DurationPeriods,
            _ => null
        };
        coupon?.CountUse();
    }

    public long? NextTotal() => CheckoutTotals.For(ScheduledPrice ?? Price, ScheduledQuantity ?? Quantity,
        Coupon is not null && CouponPeriodsLeft is null or > 0 ? Coupon : null, Currency)?.Total;

    /// <summary>UC-26 step 7: the bill of the next period is paid, and the subscription is Active in it.</summary>
    public void Renewed(Bill bill) => EnterPeriod(SubscriptionState.Active, bill);

    /// <summary>
    ///     BR-36: a suspended subscription whose bill is paid is Active again, with a new period starting on the day
    ///     of payment, which becomes its renewal day.
    /// </summary>
    public void ReactivatedOn(DateTimeOffset now)
    {
        State = SubscriptionState.Active;
        AnchorDay = now.Day;
        CurrentPeriodStart = now;
        CurrentPeriodEnd = PeriodEnd(now, Price.Interval, AnchorDay);
        TrialEnd = null;
        SuspendedAt = null;
        SuspensionEndsAt = null;
    }

    /// <summary>UC-26 AF-01 (FR-SB-10): the renewal failed; it still gives access in the period it owes.</summary>
    public void FallPastDue(Bill bill) => EnterPeriod(SubscriptionState.PastDue, bill);

    /// <summary>UC-26 AF-04: canceled at the end of the period, without a bill.</summary>
    public void EndAtPeriodEnd(DateTimeOffset now) => Cancel(now);

    /// <summary>It becomes Canceled: nothing changes it afterwards (FR-SB-29).</summary>
    public void Cancel(DateTimeOffset now)
    {
        State = SubscriptionState.Canceled;
        CanceledAt = now;
        CancelAtPeriodEnd = false;
    }

    /// <summary>The days a bill may stay unpaid after its due date before the subscription is suspended (FR-SB-14).</summary>
    public static readonly TimeSpan SuspendAfter = TimeSpan.FromDays(14);

    /// <summary>FR-SB-14: past due, its bill still unpaid 14 days after <paramref name="billDueAt" />.</summary>
    public bool DueForSuspension(DateTimeOffset billDueAt, DateTimeOffset now) =>
        State == SubscriptionState.PastDue && now >= billDueAt + SuspendAfter;

    /// <summary>FR-SB-14, FR-ST-05: suspended for the seller's suspension period, in days.</summary>
    public void Suspend(DateTimeOffset now, int suspensionDays)
    {
        State = SubscriptionState.Suspended;
        SuspendedAt = now;
        SuspensionEndsAt = now.AddDays(suspensionDays);
    }

    /// <summary>FR-SB-15: suspended, and its suspension period has ended.</summary>
    public bool DueToCancelAfterSuspension(DateTimeOffset now) =>
        State == SubscriptionState.Suspended && SuspensionEndsAt <= now;

    private void EnterPeriod(SubscriptionState state, Bill bill)
    {
        State = state;
        CurrentPeriodStart = bill.PeriodStart!.Value;
        CurrentPeriodEnd = bill.PeriodEnd!.Value;
        TrialEnd = null;
    }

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
