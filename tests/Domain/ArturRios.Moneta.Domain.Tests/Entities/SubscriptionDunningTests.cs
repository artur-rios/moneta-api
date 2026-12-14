using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Util.Test.Attributes;

namespace ArturRios.Moneta.Domain.Tests.Entities;

/// <summary>UC-27: a failed renewal's retries, the suspension, and the end of the suspension period.</summary>
public class SubscriptionDunningTests
{
    private static readonly DateTimeOffset s_now = new(2027, 3, 10, 8, 0, 0, TimeSpan.Zero);
    private static readonly Guid s_admin = Guid.NewGuid();
    private readonly Seller _seller = Seller.Create("Shop", "BR", s_now.AddYears(-1));

    private (Subscription Subscription, Bill Bill) PastDue()
    {
        var product = Product.Create(_seller, "Pro", null, ProductKind.Plan, s_admin, s_now);
        var price = Price.Create(product, new PriceTerms(1000, 300, PriceInterval.Monthly, null, false), s_admin,
            s_now);
        var checkout = Checkout.Open(Integration.Create(_seller, "App", s_admin, s_now), new CheckoutTerms(price, 1,
            null, null, "ada@example.com", null, new Dictionary<string, string>(), "https://app.example.com/ok",
            "https://app.example.com/back", s_now.AddHours(2)), s_now);
        checkout.SetCustomerDetails("ada@example.com", "Ada", "BR", null);
        var subscription = Subscription.Start(checkout,
            Customer.Create(_seller, "ada@example.com", "Ada", "BR", null, s_now), null, false, s_now);
        var bill = subscription.BillNextPeriod();
        subscription.FallPastDue(bill);
        bill.Failed(bill.DueAt);

        return (subscription, bill);
    }

    [UnitFact]
    public void GivenARenewalThatFailed_WhenItsBillIsMarkedFailed_ThenTheFirstRetryIsDueADayAfterItsDueDate()
    {
        var (_, bill) = PastDue();

        Assert.Equal(1, bill.Attempts);
        Assert.Equal(bill.DueAt.AddDays(1), bill.NextRetryAt);
    }

    [UnitFact]
    public void GivenAFailedBill_WhenEachRetryStarts_ThenTheNextIsDueThreeAndSevenDaysAfterTheDueDateThenNone()
    {
        var (_, bill) = PastDue();

        Assert.Equal(2, bill.StartRetry());
        Assert.Equal(bill.DueAt.AddDays(3), bill.NextRetryAt);
        Assert.Equal(3, bill.StartRetry());
        Assert.Equal(bill.DueAt.AddDays(7), bill.NextRetryAt);
        Assert.Equal(4, bill.StartRetry());
        Assert.Null(bill.NextRetryAt);
        Assert.Equal(4, bill.Attempts);
    }

    [UnitFact]
    public void GivenARenewalThatFailedLate_WhenItsRetriesAreSet_ThenTheyCountFromTheFailureNotTheDueDate()
    {
        var (_, bill) = PastDue();
        var failedAt = bill.DueAt.AddDays(5);

        bill.Failed(failedAt);

        Assert.Equal(failedAt.AddDays(1), bill.NextRetryAt);
        bill.StartRetry();
        Assert.Equal(failedAt.AddDays(3), bill.NextRetryAt);
        bill.StartRetry();
        Assert.Equal(failedAt.AddDays(7), bill.NextRetryAt);
    }

    [UnitFact]
    public void GivenABillWithNoRetryLeft_WhenARetryStarts_ThenItIsRefused()
    {
        var (_, bill) = PastDue();
        bill.StartRetry();
        bill.StartRetry();
        bill.StartRetry();

        Assert.Throws<InvalidOperationException>(() => bill.StartRetry());
    }

    [UnitFact]
    public void GivenASuspendedSubscription_WhenItsBillIsPaid_ThenANewPeriodStartsOnTheDayOfPayment()
    {
        var (subscription, bill) = PastDue();
        subscription.Suspend(bill.DueAt.AddDays(14), 30);
        var paidAt = new DateTimeOffset(2027, 5, 20, 9, 30, 0, TimeSpan.Zero);

        subscription.ReactivatedOn(paidAt);

        Assert.Equal(SubscriptionState.Active, subscription.State);
        Assert.Equal((paidAt, new DateTimeOffset(2027, 6, 20, 9, 30, 0, TimeSpan.Zero)),
            (subscription.CurrentPeriodStart, subscription.CurrentPeriodEnd));
        Assert.Equal(20, subscription.AnchorDay);
        Assert.Null(subscription.SuspendedAt);
        Assert.Null(subscription.SuspensionEndsAt);
    }

    [UnitFact]
    public void GivenAFailedBill_WhenItIsPaid_ThenNoRetryIsLeft()
    {
        var (_, bill) = PastDue();

        bill.MarkPaid(s_now);

        Assert.Null(bill.NextRetryAt);
    }

    [UnitFact]
    public void GivenAPastDueSubscription_WhenFourteenDaysPassTheDueDate_ThenItIsDueForSuspension()
    {
        var (subscription, bill) = PastDue();

        Assert.False(subscription.DueForSuspension(bill.DueAt, bill.DueAt.AddDays(14).AddSeconds(-1)));
        Assert.True(subscription.DueForSuspension(bill.DueAt, bill.DueAt.AddDays(14)));
    }

    [UnitFact]
    public void GivenAPastDueSubscription_WhenSuspended_ThenItGivesNoAccessUntilTheSellersSuspensionPeriodEnds()
    {
        var (subscription, bill) = PastDue();
        var at = bill.DueAt.AddDays(14);

        subscription.Suspend(at, 30);

        Assert.Equal(SubscriptionState.Suspended, subscription.State);
        Assert.False(subscription.GivesAccess);
        Assert.Equal((at, at.AddDays(30)), (subscription.SuspendedAt!.Value, subscription.SuspensionEndsAt!.Value));
        Assert.False(subscription.DueForSuspension(bill.DueAt, at.AddDays(1)));
        Assert.False(subscription.DueToCancelAfterSuspension(at.AddDays(30).AddSeconds(-1)));
        Assert.True(subscription.DueToCancelAfterSuspension(at.AddDays(30)));
    }

    [UnitFact]
    public void GivenASuspendedSubscription_WhenItsSuspensionPeriodEnds_ThenItIsCanceled()
    {
        var (subscription, bill) = PastDue();
        subscription.Suspend(bill.DueAt.AddDays(14), 30);
        var end = subscription.SuspensionEndsAt!.Value;

        subscription.Cancel(end);

        Assert.Equal((SubscriptionState.Canceled, end), (subscription.State, subscription.CanceledAt!.Value));
        Assert.False(subscription.DueToCancelAfterSuspension(end.AddDays(1)));
    }

    [UnitFact]
    public void GivenAnActiveSubscription_WhenAsked_ThenItIsNeitherDueForSuspensionNorCancellation()
    {
        var (subscription, bill) = PastDue();
        subscription.Renewed(bill);

        Assert.False(subscription.DueForSuspension(bill.DueAt, bill.DueAt.AddDays(20)));
        Assert.False(subscription.DueToCancelAfterSuspension(bill.DueAt.AddDays(60)));
    }
}
