using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Util.Test.Attributes;

namespace ArturRios.Moneta.Domain.Tests.Entities;

/// <summary>UC-26: a subscription's periods, the bill of its next period, and what its outcome makes of it.</summary>
public class SubscriptionRenewalTests
{
    private static readonly DateTimeOffset s_now = new(2027, 1, 31, 9, 30, 0, TimeSpan.Zero);
    private static readonly Guid s_admin = Guid.NewGuid();
    private readonly Seller _seller = Seller.Create("Shop", "BR", s_now.AddYears(-1));
    private readonly Product _product;

    public SubscriptionRenewalTests() =>
        _product = Product.Create(_seller, "Pro", null, ProductKind.Plan, s_admin, s_now);

    private Price PriceOf(long brl, PriceInterval interval = PriceInterval.Monthly, int? trial = null,
        bool perSeat = false) =>
        Price.Create(_product, new PriceTerms(brl, brl / 4, interval, trial, perSeat), s_admin, s_now);

    private Subscription Start(Price price, int quantity = 1, Coupon? coupon = null, bool trial = false,
        DateTimeOffset? at = null)
    {
        var now = at ?? s_now;
        var checkout = Checkout.Open(Integration.Create(_seller, "App", s_admin, now), new CheckoutTerms(price,
            quantity, coupon, null, "ada@example.com", null, new Dictionary<string, string>(),
            "https://app.example.com/ok", "https://app.example.com/back", now.AddHours(2)), now);
        checkout.SetCustomerDetails("ada@example.com", "Ada", "BR", null);
        var customer = Customer.Create(_seller, "ada@example.com", "Ada", "BR", null, now);

        return Subscription.Start(checkout, customer, null, trial, now);
    }

    private Coupon CouponOf(CouponDuration duration, int? periods = null) => Coupon.Create(_seller,
        new CouponTerms("SAVE10", 10m, null, null, duration, periods, null, null), [], s_admin, s_now);

    [UnitTheory]
    [InlineData("2027-01-31", 31, PriceInterval.Monthly, "2027-02-28")]
    [InlineData("2027-02-28", 31, PriceInterval.Monthly, "2027-03-31")]
    [InlineData("2027-04-30", 31, PriceInterval.Monthly, "2027-05-31")]
    [InlineData("2027-01-15", 15, PriceInterval.Monthly, "2027-02-15")]
    [InlineData("2028-02-29", 29, PriceInterval.Yearly, "2029-02-28")]
    [InlineData("2029-02-28", 29, PriceInterval.Yearly, "2030-02-28")]
    public void GivenAPeriodStart_WhenItsEndIsComputed_ThenItFollowsTheStartDayAndEndsAShortMonthOnItsLastDay(
        string start, int anchorDay, PriceInterval interval, string expected)
    {
        var from = DateTimeOffset.Parse($"{start}T09:30:00+00:00");

        var end = Subscription.PeriodEnd(from, interval, anchorDay);

        Assert.Equal(DateTimeOffset.Parse($"{expected}T09:30:00+00:00"), end);
    }

    [UnitFact]
    public void GivenAnActiveSubscriptionWhosePeriodEnded_WhenAsked_ThenItIsDueForRenewal()
    {
        var subscription = Start(PriceOf(1000));

        Assert.False(subscription.DueForRenewal(subscription.CurrentPeriodEnd.AddSeconds(-1)));
        Assert.True(subscription.DueForRenewal(subscription.CurrentPeriodEnd));
    }

    [UnitFact]
    public void GivenATrialThatEnded_WhenAsked_ThenItIsDueForItsFirstBill()
    {
        var subscription = Start(PriceOf(1000, trial: 14), trial: true);

        Assert.Equal(SubscriptionState.Trialing, subscription.State);
        Assert.True(subscription.DueForRenewal(subscription.TrialEnd!.Value));
    }

    [UnitFact]
    public void GivenASubscriptionSetToCancelAtItsPeriodEnd_WhenThePeriodEnds_ThenItIsNotRenewedButEnded()
    {
        var subscription = Start(PriceOf(1000));
        subscription.SetCancelAtPeriodEnd(true);

        Assert.False(subscription.DueForRenewal(subscription.CurrentPeriodEnd));
        Assert.True(subscription.DueToEnd(subscription.CurrentPeriodEnd));
        Assert.False(subscription.DueToEnd(subscription.CurrentPeriodEnd.AddSeconds(-1)));

        subscription.EndAtPeriodEnd(subscription.CurrentPeriodEnd);

        Assert.Equal(SubscriptionState.Canceled, subscription.State);
        Assert.Equal(subscription.CurrentPeriodEnd, subscription.CanceledAt);
        Assert.False(subscription.GivesAccess);
        Assert.False(subscription.DueToEnd(subscription.CurrentPeriodEnd.AddDays(1)));
    }

    [UnitFact]
    public void GivenAPastDueSubscription_WhenItsPeriodEnds_ThenItIsNotRenewedAgain()
    {
        var subscription = Start(PriceOf(1000));
        subscription.FallPastDue(subscription.BillNextPeriod());

        Assert.False(subscription.DueForRenewal(subscription.CurrentPeriodEnd));
    }

    [UnitFact]
    public void GivenADueSubscription_WhenItsNextPeriodIsBilled_ThenTheBillIsThePriceTimesTheQuantityForThatPeriod()
    {
        var subscription = Start(PriceOf(1000, perSeat: true), quantity: 3);
        var end = subscription.CurrentPeriodEnd;

        var bill = subscription.BillNextPeriod();

        Assert.Equal(BillReason.Renewal, bill.Reason);
        Assert.Equal(BillState.Open, bill.State);
        Assert.Equal("BRL", bill.Currency);
        Assert.Equal(3000, bill.Total);
        Assert.Equal(end, bill.DueAt);
        Assert.Equal(end, bill.PeriodStart);
        Assert.Equal(Subscription.PeriodEnd(end, PriceInterval.Monthly, subscription.AnchorDay), bill.PeriodEnd);
        Assert.Same(subscription, bill.Subscription);
        Assert.Same(subscription.Customer, bill.Customer);
        var line = Assert.Single(bill.Lines);
        Assert.Equal(("Pro", 3, 3000L), (line.Description, line.Quantity, line.Amount));
    }

    [UnitFact]
    public void GivenAForeverCoupon_WhenPeriodsAreBilled_ThenEachBillIsDiscountedAndTheCouponStays()
    {
        var subscription = Start(PriceOf(1000), coupon: CouponOf(CouponDuration.Forever));

        var first = subscription.BillNextPeriod();
        subscription.Renewed(first);
        var second = subscription.BillNextPeriod();

        Assert.Equal(900, first.Total);
        Assert.Equal(900, second.Total);
        Assert.Equal(("SAVE10", -100L), (second.Lines[1].Description, second.Lines[1].Amount));
        Assert.NotNull(subscription.Coupon);
    }

    [UnitFact]
    public void GivenARepeatingCouponWithOnePeriodLeft_WhenTwoPeriodsAreBilled_ThenOnlyTheFirstIsDiscounted()
    {
        // Three periods: the checkout's bill used one.
        var subscription = Start(PriceOf(1000), coupon: CouponOf(CouponDuration.Repeating, 2));

        var first = subscription.BillNextPeriod();
        subscription.Renewed(first);
        var second = subscription.BillNextPeriod();

        Assert.Equal(900, first.Total);
        Assert.Equal(1000, second.Total);
        Assert.Single(second.Lines);
        Assert.Null(subscription.Coupon);
        Assert.Null(subscription.CouponPeriodsLeft);
    }

    [UnitFact]
    public void GivenAOnceCouponTheCheckoutUsed_WhenTheNextPeriodIsBilled_ThenItCarriesTheFullPrice()
    {
        var subscription = Start(PriceOf(1000), coupon: CouponOf(CouponDuration.Once));

        var bill = subscription.BillNextPeriod();

        Assert.Equal(1000, bill.Total);
        Assert.Null(subscription.Coupon);
    }

    [UnitFact]
    public void GivenAOnceCouponAndATrial_WhenTheFirstPeriodIsBilled_ThenThatBillIsDiscounted()
    {
        var subscription = Start(PriceOf(1000, trial: 7), coupon: CouponOf(CouponDuration.Once), trial: true);

        var bill = subscription.BillNextPeriod();

        Assert.Equal(900, bill.Total);
        Assert.Equal(subscription.TrialEnd, bill.PeriodStart);
    }

    [UnitFact]
    public void GivenADecreaseScheduledForTheRenewal_WhenTheNextPeriodIsBilled_ThenItIsBilledAtTheScheduledTerms()
    {
        var subscription = Start(PriceOf(3000, perSeat: true), quantity: 4);
        var cheaper = PriceOf(2000, PriceInterval.Yearly, perSeat: true);
        subscription.ScheduleChange(cheaper, 2);

        var bill = subscription.BillNextPeriod();

        Assert.Equal(4000, bill.Total);
        Assert.Same(cheaper, subscription.Price);
        Assert.Equal(2, subscription.Quantity);
        Assert.Null(subscription.ScheduledPrice);
        Assert.Null(subscription.ScheduledQuantity);
        Assert.Equal(Subscription.PeriodEnd(bill.PeriodStart!.Value, PriceInterval.Yearly, subscription.AnchorDay),
            bill.PeriodEnd);
    }

    [UnitFact]
    public void GivenARenewalBillPaid_WhenTheSubscriptionIsRenewed_ThenItIsActiveInTheBillsPeriod()
    {
        var subscription = Start(PriceOf(1000, trial: 7), trial: true);
        var bill = subscription.BillNextPeriod();

        subscription.Renewed(bill);

        Assert.Equal(SubscriptionState.Active, subscription.State);
        Assert.Equal((bill.PeriodStart!.Value, bill.PeriodEnd!.Value),
            (subscription.CurrentPeriodStart, subscription.CurrentPeriodEnd));
        Assert.Null(subscription.TrialEnd);
        Assert.True(subscription.GivesAccess);
    }

    [UnitFact]
    public void GivenARenewalThatFailed_WhenTheSubscriptionFallsPastDue_ThenItStillGivesAccessInTheBillsPeriod()
    {
        var subscription = Start(PriceOf(1000));
        var bill = subscription.BillNextPeriod();

        subscription.FallPastDue(bill);

        Assert.Equal(SubscriptionState.PastDue, subscription.State);
        Assert.Equal((bill.PeriodStart!.Value, bill.PeriodEnd!.Value),
            (subscription.CurrentPeriodStart, subscription.CurrentPeriodEnd));
        Assert.True(subscription.GivesAccess);
    }

    [UnitFact]
    public void GivenAYearlySubscription_WhenSevenDaysAreLeft_ThenItIsRemindedOnceForThatRenewal()
    {
        var subscription = Start(PriceOf(12000, PriceInterval.Yearly));
        var end = subscription.CurrentPeriodEnd;

        Assert.False(subscription.DueForRenewalReminder(end.AddDays(-7).AddSeconds(-1)));
        Assert.True(subscription.DueForRenewalReminder(end.AddDays(-7)));

        subscription.RemindRenewal();

        Assert.False(subscription.DueForRenewalReminder(end.AddDays(-6)));
    }

    [UnitFact]
    public void GivenAMonthlySubscriptionOrOneCanceling_WhenSevenDaysAreLeft_ThenNoReminderIsDue()
    {
        var monthly = Start(PriceOf(1000));
        var canceling = Start(PriceOf(12000, PriceInterval.Yearly));
        canceling.SetCancelAtPeriodEnd(true);

        Assert.False(monthly.DueForRenewalReminder(monthly.CurrentPeriodEnd.AddDays(-3)));
        Assert.False(canceling.DueForRenewalReminder(canceling.CurrentPeriodEnd.AddDays(-3)));
    }

    [UnitFact]
    public void GivenATrial_WhenThreeDaysAreLeft_ThenItsEndingIsAnnouncedOnce()
    {
        var subscription = Start(PriceOf(1000, trial: 14), trial: true);
        var end = subscription.TrialEnd!.Value;

        Assert.False(subscription.DueForTrialEndingNotice(end.AddDays(-3).AddSeconds(-1)));
        Assert.True(subscription.DueForTrialEndingNotice(end.AddDays(-3)));

        subscription.AnnounceTrialEnding(end.AddDays(-3));

        Assert.False(subscription.DueForTrialEndingNotice(end.AddDays(-2)));
    }

    [UnitFact]
    public void GivenASavedCard_WhenItIsChargedForABill_ThenThePaymentNamesTheCardItsAccountAndTheAttempt()
    {
        var subscription = Start(PriceOf(1000));
        var account = PaymentAccount.Connect(_seller, "first", "creds", 1, new Dictionary<string, string>(),
            [PaymentMethodKind.Card], ["BRL"], s_admin, s_now);
        var card = PaymentMethod.Card(subscription.Customer, account, "pm_1", "cus_1", "visa", "4242", 12, 2030, "BR",
            s_now);
        var bill = subscription.BillNextPeriod();

        var payment = Payment.Charge(bill, card, 2, s_now);

        Assert.Equal((PaymentKind.Card, PaymentState.Pending, 1000L, 2),
            (payment.Method, payment.State, payment.Amount, payment.Attempt));
        Assert.Same(card, payment.PaymentMethod);
        Assert.Same(account, payment.PaymentAccount);
        Assert.NotEqual(Guid.Empty, payment.IdempotencyKey);
        Assert.True(card.Usable);
    }

    [UnitFact]
    public void GivenACardOfARemovedAccountOrMarkedUnusable_WhenAsked_ThenItIsNotUsable()
    {
        var customer = Customer.Create(_seller, "ada@example.com", "Ada", "BR", null, s_now);
        var account = PaymentAccount.Connect(_seller, "first", "creds", 1, new Dictionary<string, string>(),
            [PaymentMethodKind.Card], ["BRL"], s_admin, s_now);
        var card = PaymentMethod.Card(customer, account, "pm_1", "cus_1", "visa", "4242", 12, 2030, "BR", s_now);
        var other = PaymentMethod.Card(customer, account, "pm_2", "cus_1", "visa", "4444", 12, 2030, "BR", s_now);

        account.Remove(s_admin, s_now);
        other.MarkUnusable();

        Assert.False(card.Usable);
        Assert.False(other.Usable);
    }

    [UnitFact]
    public void GivenADecreaseScheduledAndACoupon_WhenTheNextTotalIsAsked_ThenItIsWhatTheRenewalWillBill()
    {
        var subscription = Start(PriceOf(3000, perSeat: true), quantity: 4, coupon: CouponOf(CouponDuration.Forever));
        subscription.ScheduleChange(null, 2);

        var expected = subscription.NextTotal();
        var bill = subscription.BillNextPeriod();

        Assert.Equal(5400, expected);
        Assert.Equal(bill.Total, expected);
    }

    [UnitFact]
    public void GivenTwoCards_WhenTheyAreChosen_ThenOneIsTheDefaultAndTheOtherTheBackupButNeverTheSame()
    {
        var subscription = Start(PriceOf(1000));
        var account = PaymentAccount.Connect(_seller, "first", "creds", 1, new Dictionary<string, string>(),
            [PaymentMethodKind.Card], ["BRL"], s_admin, s_now);
        var first = PaymentMethod.Card(subscription.Customer, account, "pm_1", "cus_1", "visa", "4242", 12, 2030,
            "BR", s_now);
        var second = PaymentMethod.Card(subscription.Customer, account, "pm_2", "cus_1", "visa", "4444", 12, 2030,
            "BR", s_now);

        subscription.UseMethods(first, second);

        Assert.Same(first, subscription.DefaultMethod);
        Assert.Same(second, subscription.BackupMethod);
        Assert.Throws<ArgumentException>(() => subscription.UseMethods(first, first));
    }
}
