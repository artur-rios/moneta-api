using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Util.Test.Attributes;

namespace ArturRios.Moneta.Domain.Tests.Entities;

/// <summary>UC-28: what a change of price or seats costs, and when it applies (BR-37, BR-50).</summary>
public class SubscriptionChangeTests
{
    private static readonly DateTimeOffset s_start = new(2027, 3, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly Guid s_admin = Guid.NewGuid();
    private readonly Seller _seller = Seller.Create("Shop", "BR", s_start.AddYears(-1));
    private readonly Product _product;

    public SubscriptionChangeTests() =>
        _product = Product.Create(_seller, "Pro", null, ProductKind.Plan, s_admin, s_start);

    private Price PriceOf(long brl, PriceInterval interval = PriceInterval.Monthly, bool perSeat = false,
        int? trial = null) =>
        Price.Create(_product, new PriceTerms(brl, null, interval, trial, perSeat), s_admin, s_start);

    private Subscription Start(Price price, int quantity = 1, Coupon? coupon = null, bool trial = false)
    {
        var checkout = Checkout.Open(Integration.Create(_seller, "App", s_admin, s_start), new CheckoutTerms(price,
            quantity, coupon, null, "ada@example.com", null, new Dictionary<string, string>(),
            "https://app.example.com/ok", "https://app.example.com/back", s_start.AddHours(2)), s_start);
        checkout.SetCustomerDetails("ada@example.com", "Ada", "BR", null);
        var customer = Customer.Create(_seller, "ada@example.com", "Ada", "BR", null, s_start);

        return Subscription.Start(checkout, customer, null, trial, s_start);
    }

    private Coupon PercentOff(decimal percent) => Coupon.Create(_seller,
        new CouponTerms("SAVE", percent, null, null, CouponDuration.Forever, null, null, null), [], s_admin, s_start);

    private Coupon AmountOff(long amount) => Coupon.Create(_seller,
        new CouponTerms("OFF", null, amount, "BRL", CouponDuration.Forever, null, null, null), [], s_admin, s_start);

    /// <summary>March has 31 days: halfway is 15.5 days in.</summary>
    private static DateTimeOffset Halfway(Subscription subscription) =>
        subscription.CurrentPeriodStart + (subscription.CurrentPeriodEnd - subscription.CurrentPeriodStart) / 2;

    [UnitFact]
    public void GivenAnUpgradeHalfwayThroughTheMonth_WhenProrated_ThenBillsHalfTheDifferenceInCentavos()
    {
        // Arrange
        var subscription = Start(PriceOf(5_100));
        var higherPrice = PriceOf(10_000);

        // Act
        var change = subscription.PlanChange(higherPrice, 1, Halfway(subscription));

        // Assert
        Assert.Equal(PlanChangeTiming.AtOnce, change.Timing);
        Assert.Equal(2_450, change.Total);
        Assert.False(change.StartsNewPeriod);
    }

    [UnitFact]
    public void GivenSeatsAddedAThirdOfTheWayThrough_WhenProrated_ThenTheDifferenceRoundsToTheNearestCentavo()
    {
        var subscription = Start(PriceOf(1_000, perSeat: true), quantity: 2);
        var now = subscription.CurrentPeriodStart + (subscription.CurrentPeriodEnd - subscription.CurrentPeriodStart) / 3;

        var change = subscription.PlanChange(subscription.Price, 3, now);

        // 1,000 for two thirds of the period: 666.67.
        Assert.Equal(PlanChangeTiming.AtOnce, change.Timing);
        Assert.Equal(667, change.Total);
        Assert.Equal(3, change.Quantity);
    }

    [UnitFact]
    public void GivenAPercentageCoupon_WhenAnUpgradeIsProrated_ThenTheCouponTakesItsShareOfTheDifference()
    {
        var subscription = Start(PriceOf(5_100), coupon: PercentOff(10m));

        var change = subscription.PlanChange(PriceOf(10_000), 1, Halfway(subscription));

        Assert.Equal(2_205, change.Total);
        Assert.Equal([2_450, -245], change.Lines.Select(line => line.Amount));
        Assert.Equal("SAVE", change.Lines[1].Description);
    }

    [UnitFact]
    public void GivenAFixedAmountCoupon_WhenAnUpgradeIsProrated_ThenTheDifferenceIsBilledInFull()
    {
        var subscription = Start(PriceOf(5_100), coupon: AmountOff(500));

        var change = subscription.PlanChange(PriceOf(10_000), 1, Halfway(subscription));

        Assert.Equal(2_450, change.Total);
        Assert.Single(change.Lines);
    }

    [UnitFact]
    public void GivenAMonthlySubscription_WhenItMovesToYearly_ThenAYearStartsTodayLessTheUnusedPartOfTheMonth()
    {
        var subscription = Start(PriceOf(5_000));
        var now = Halfway(subscription);

        var change = subscription.PlanChange(PriceOf(50_000, PriceInterval.Yearly), 1, now);

        Assert.Equal(PlanChangeTiming.AtOnce, change.Timing);
        Assert.True(change.StartsNewPeriod);
        Assert.Equal(47_500, change.Total);
        Assert.Equal([50_000, -2_500], change.Lines.Select(line => line.Amount));
        Assert.Equal(now, change.PeriodStart);
        Assert.Equal(Subscription.PeriodEnd(now, PriceInterval.Yearly, now.Day), change.PeriodEnd);
    }

    [UnitFact]
    public void GivenAPercentageCoupon_WhenMovingToYearly_ThenTheCreditIsWhatWasPaidAndTheYearIsDiscounted()
    {
        var subscription = Start(PriceOf(5_000), coupon: PercentOff(10m));

        var change = subscription.PlanChange(PriceOf(50_000, PriceInterval.Yearly), 1, Halfway(subscription));

        // The year: 50,000 less 10%; the credit: half of the 4,500 paid.
        Assert.Equal(45_000 - 2_250, change.Total);
    }

    [UnitFact]
    public void GivenACreditLargerThanTheNewPeriod_WhenMovingToYearly_ThenTheBillIsZeroNeverBelow()
    {
        var subscription = Start(PriceOf(5_000, perSeat: true), quantity: 30);

        var change = subscription.PlanChange(PriceOf(1_000, PriceInterval.Yearly), 1, s_start);

        Assert.Equal(0, change.Total);
        Assert.Equal(0, change.Lines.Sum(line => line.Amount));
    }

    [UnitTheory]
    [InlineData(3_000, 1)]
    [InlineData(2_500, 4)]
    public void GivenACheaperOrEqualPriceOrFewerSeats_WhenChanged_ThenTheChangeWaitsForTheRenewal(long amount,
        int quantity)
    {
        var subscription = Start(PriceOf(5_000, perSeat: true), quantity: 2);

        var change = subscription.PlanChange(PriceOf(amount, perSeat: true), quantity, Halfway(subscription));

        Assert.Equal(PlanChangeTiming.AtRenewal, change.Timing);
        Assert.Equal(0, change.Total);
    }

    [UnitFact]
    public void GivenAYearlySubscription_WhenItMovesToMonthly_ThenTheChangeWaitsForTheRenewal()
    {
        var subscription = Start(PriceOf(50_000, PriceInterval.Yearly));

        var change = subscription.PlanChange(PriceOf(9_000), 1, s_start.AddMonths(2));

        Assert.Equal(PlanChangeTiming.AtRenewal, change.Timing);
    }

    [UnitFact]
    public void GivenAScheduledChange_WhenTheCurrentTermsAreAskedFor_ThenNothingIsScheduledAnyMore()
    {
        var price = PriceOf(5_000, perSeat: true);
        var subscription = Start(price, quantity: 3);
        subscription.ApplyChange(subscription.PlanChange(price, 2, Halfway(subscription)));

        var change = subscription.PlanChange(price, 3, Halfway(subscription));
        subscription.ApplyChange(change);

        Assert.Equal(PlanChangeTiming.Unchanged, change.Timing);
        Assert.Null(subscription.ScheduledQuantity);
        Assert.Null(subscription.ScheduledPrice);
    }

    [UnitFact]
    public void GivenAScheduledDecrease_WhenApplied_ThenTheRenewalBillsTheNewTerms()
    {
        var subscription = Start(PriceOf(5_000));
        var cheaper = PriceOf(3_000);

        subscription.ApplyChange(subscription.PlanChange(cheaper, 1, Halfway(subscription)));

        Assert.Same(cheaper, subscription.ScheduledPrice);
        Assert.Equal(3_000, subscription.NextTotal());
        Assert.NotSame(cheaper, subscription.Price);
    }

    [UnitFact]
    public void GivenAScheduledDecrease_WhenAnIncreaseIsApplied_ThenItReplacesTheScheduledChange()
    {
        var subscription = Start(PriceOf(5_000));
        subscription.ApplyChange(subscription.PlanChange(PriceOf(3_000), 1, Halfway(subscription)));
        var higher = PriceOf(8_000);

        subscription.ApplyChange(subscription.PlanChange(higher, 1, Halfway(subscription)));

        Assert.Same(higher, subscription.Price);
        Assert.Null(subscription.ScheduledPrice);
    }

    [UnitFact]
    public void GivenAMoveToYearly_WhenApplied_ThenThePeriodStartsTodayAndRenewsOnTodaysDay()
    {
        var subscription = Start(PriceOf(5_000));
        var now = new DateTimeOffset(2027, 3, 20, 8, 0, 0, TimeSpan.Zero);
        var yearly = PriceOf(50_000, PriceInterval.Yearly);

        subscription.ApplyChange(subscription.PlanChange(yearly, 1, now));

        Assert.Same(yearly, subscription.Price);
        Assert.Equal(now, subscription.CurrentPeriodStart);
        Assert.Equal(new DateTimeOffset(2028, 3, 20, 8, 0, 0, TimeSpan.Zero), subscription.CurrentPeriodEnd);
        Assert.Equal(20, subscription.AnchorDay);
    }

    [UnitTheory]
    [InlineData(9_000, PriceInterval.Monthly, 1)]
    [InlineData(2_000, PriceInterval.Monthly, 1)]
    [InlineData(90_000, PriceInterval.Yearly, 1)]
    public void GivenATrial_WhenChanged_ThenTheChangeAppliesAtOnceAndNothingIsBilled(long amount,
        PriceInterval interval, int quantity)
    {
        var subscription = Start(PriceOf(5_000, trial: 14), trial: true);
        var trialEnd = subscription.CurrentPeriodEnd;
        var price = PriceOf(amount, interval);

        var change = subscription.PlanChange(price, quantity, s_start.AddDays(3));
        subscription.ApplyChange(change);

        Assert.Equal(PlanChangeTiming.AtOnce, change.Timing);
        Assert.Equal(0, change.Total);
        Assert.Empty(change.Lines);
        Assert.Same(price, subscription.Price);
        Assert.Equal(trialEnd, subscription.CurrentPeriodEnd);
        Assert.Equal(SubscriptionState.Trialing, subscription.State);
    }

    [UnitFact]
    public void GivenAnIncrease_WhenItsBillIsMade_ThenItIsAChangeBillThatNamesTheTermsItPaysFor()
    {
        var subscription = Start(PriceOf(5_100));
        var higher = PriceOf(10_000);
        var now = Halfway(subscription);
        var change = subscription.PlanChange(higher, 1, now);

        var bill = Bill.ForChange(subscription, change, now);

        Assert.Equal(BillReason.Change, bill.Reason);
        Assert.Equal(2_450, bill.Total);
        Assert.Equal("BRL", bill.Currency);
        Assert.Equal(now, bill.DueAt);
        Assert.Equal(BillState.Open, bill.State);
        Assert.Same(subscription, bill.Subscription);
        Assert.Same(higher, bill.ChangePrice);
        Assert.Equal(1, bill.ChangeQuantity);
        Assert.False(bill.ChangeStartsPeriod);
        Assert.Equal(now, bill.PeriodStart);
        Assert.Equal(subscription.CurrentPeriodEnd, bill.PeriodEnd);
    }

    [UnitFact]
    public void GivenAPaidChangeBill_WhenItsTermsAreApplied_ThenTheSubscriptionTakesThem()
    {
        var subscription = Start(PriceOf(5_000));
        var now = Halfway(subscription);
        var yearly = PriceOf(50_000, PriceInterval.Yearly);
        var bill = Bill.ForChange(subscription, subscription.PlanChange(yearly, 1, now), now);

        subscription.ApplyChange(bill);

        Assert.Same(yearly, subscription.Price);
        Assert.Equal(now, subscription.CurrentPeriodStart);
        Assert.Equal(bill.PeriodEnd, subscription.CurrentPeriodEnd);
    }

    [UnitFact]
    public void GivenACouponSetMidPeriod_WhenTheNextPeriodIsBilled_ThenItIsDiscountedForItsPeriods()
    {
        var subscription = Start(PriceOf(5_000));
        var coupon = Coupon.Create(_seller,
            new CouponTerms("TWICE", 10m, null, null, CouponDuration.Repeating, 2, null, null), [], s_admin, s_start);

        subscription.SetCoupon(coupon);

        Assert.Same(coupon, subscription.Coupon);
        Assert.Equal(2, subscription.CouponPeriodsLeft);
        Assert.Equal(1, coupon.Uses);
        Assert.Equal(4_500, subscription.BillNextPeriod().Total);
    }

    [UnitFact]
    public void GivenACoupon_WhenRemoved_ThenTheNextPeriodIsBilledInFull()
    {
        var subscription = Start(PriceOf(5_000), coupon: PercentOff(10m));

        subscription.SetCoupon(null);

        Assert.Null(subscription.Coupon);
        Assert.Null(subscription.CouponPeriodsLeft);
        Assert.Equal(5_000, subscription.BillNextPeriod().Total);
    }
}
