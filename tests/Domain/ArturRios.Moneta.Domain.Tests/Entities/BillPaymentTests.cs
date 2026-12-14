using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Util.Test.Attributes;

namespace ArturRios.Moneta.Domain.Tests.Entities;

/// <summary>UC-30: a customer pays an overdue bill, by card, as at a checkout.</summary>
public class BillPaymentTests
{
    private static readonly DateTimeOffset s_start = new(2027, 3, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly Guid s_admin = Guid.NewGuid();
    private readonly Seller _seller = Seller.Create("Shop", "BR", s_start.AddYears(-1));
    private readonly Customer _customer;
    private readonly Subscription _subscription;
    private readonly PaymentAccount _first;
    private readonly PaymentAccount _second;

    public BillPaymentTests()
    {
        var product = Product.Create(_seller, "Pro", null, ProductKind.Plan, s_admin, s_start);
        var price = Price.Create(product, new PriceTerms(5_000, null, PriceInterval.Monthly, null, false), s_admin,
            s_start);
        var checkout = Checkout.Open(Integration.Create(_seller, "App", s_admin, s_start), new CheckoutTerms(price, 1,
            null, null, "ada@example.com", null, new Dictionary<string, string>(), "https://app.example.com/ok",
            "https://app.example.com/back", s_start.AddHours(2)), s_start);
        checkout.SetCustomerDetails("ada@example.com", "Ada", "BR", null);
        _customer = Customer.Create(_seller, "ada@example.com", "Ada", "BR", null, s_start);
        _subscription = Subscription.Start(checkout, _customer, null, false, s_start);
        _first = Account(7);
        _second = Account(8);
    }

    private PaymentAccount Account(long id)
    {
        var account = PaymentAccount.Connect(_seller, "stripe", "creds", 1, new Dictionary<string, string>(),
            [PaymentMethodKind.Card], ["BRL"], s_admin, s_start);
        account.Id = id;

        return account;
    }

    private Bill Overdue()
    {
        var bill = Bill.ForRenewal(_subscription, new CheckoutTotals(5_000, 5_000, 0, 5_000), null,
            _subscription.CurrentPeriodEnd, _subscription.CurrentPeriodEnd.AddMonths(1));
        _subscription.FallPastDue(bill);

        return bill;
    }

    [UnitFact]
    public void GivenAPastDueSubscriptionsOpenRenewalBill_WhenAsked_ThenTheCustomerMayPayIt()
    {
        // Arrange
        var bill = Overdue();

        // Act
        var payable = bill.PayableByCustomer;

        // Assert
        Assert.True(payable);
    }

    [UnitFact]
    public void GivenASuspendedSubscription_WhenAsked_ThenItsBillMayStillBePaid()
    {
        var bill = Overdue();
        _subscription.Suspend(s_start.AddDays(50), 30);

        Assert.True(bill.PayableByCustomer);
    }

    [UnitFact]
    public void GivenAPaidOrVoidBill_WhenAsked_ThenNothingIsLeftToPay()
    {
        var paid = Overdue();
        paid.MarkPaid(s_start.AddDays(40));
        var voided = Overdue();
        voided.Void();

        Assert.False(paid.PayableByCustomer);
        Assert.False(voided.PayableByCustomer);
    }

    [UnitFact]
    public void GivenAnActiveSubscription_WhenItsOpenBillIsAsked_ThenItIsNotOverdue()
    {
        var bill = Bill.ForRenewal(_subscription, new CheckoutTotals(5_000, 5_000, 0, 5_000), null,
            _subscription.CurrentPeriodEnd, _subscription.CurrentPeriodEnd.AddMonths(1));

        Assert.False(bill.PayableByCustomer);
    }

    [UnitFact]
    public void GivenAnAttempt_WhenTheBankAsksTheCustomer_ThenItsPaymentIsAtTheBankStep()
    {
        var bill = Overdue();
        var key = Guid.NewGuid();

        bill.StartPayAttempt(_first, key);
        var payment = Payment.ByCustomer(bill, _first, key, s_start);
        var other = Payment.ByCustomer(bill, _first, Guid.NewGuid(), s_start);
        var before = bill.AtBankStep(payment);
        bill.AwaitPayConfirmation("seti_1");

        Assert.False(before);
        Assert.True(bill.AtBankStep(payment));
        Assert.False(bill.AtBankStep(other));
        Assert.Equal((_first, key, "seti_1"), (bill.PayAccount, bill.PayAttemptKey, bill.PayConfirmationId));
    }

    [UnitFact]
    public void GivenANewAttempt_WhenItStarts_ThenTheLastOnesBankStepIsForgotten()
    {
        var bill = Overdue();
        bill.StartPayAttempt(_first, Guid.NewGuid());
        bill.AwaitPayConfirmation("seti_1");

        bill.StartPayAttempt(_second, Guid.NewGuid());

        Assert.Null(bill.PayConfirmationId);
        Assert.Same(_second, bill.PayAccount);
    }

    [UnitFact]
    public void GivenAnAccountThatFailed_WhenTheAttemptIsReleased_ThenItIsSkippedAndNamedOnce()
    {
        var bill = Overdue();
        bill.StartPayAttempt(_first, Guid.NewGuid());

        bill.PayAccountFailed(_first);
        bill.PayAccountFailed(_first);
        bill.ReleasePayAttempt();

        Assert.True(bill.PayFailedAt(_first));
        Assert.False(bill.PayFailedAt(_second));
        Assert.Equal([7L], bill.PayFailedAccountIds);
        Assert.Null(bill.PayAttemptKey);
        Assert.Null(bill.PayAccount);
    }

    [UnitFact]
    public void GivenTheCustomersPayments_WhenCreated_ThenNeitherCountsAsARetry()
    {
        var bill = Overdue();
        var method = PaymentMethod.Card(_customer, _first, "pm_1", "cus_1", "visa", "4242", 12, 2030, "BR", s_start);

        var byCard = Payment.ByCustomer(bill, _first, Guid.NewGuid(), s_start);
        var bySavedCard = Payment.ByCustomer(bill, method, s_start);

        Assert.Equal(Payment.CustomerAttempt, byCard.Attempt);
        Assert.Equal(Payment.CustomerAttempt, bySavedCard.Attempt);
        Assert.True(byCard.ByTheCustomer);
        Assert.Same(method, bySavedCard.PaymentMethod);
        Assert.Equal((PaymentState.Pending, 5_000L), (byCard.State, byCard.Amount));
    }

    [UnitFact]
    public void GivenAnAbandonedBankStep_WhenTheCompanyConfirmsItLate_ThenItSucceeds()
    {
        var bill = Overdue();
        var payment = Payment.ByCustomer(bill, _first, Guid.NewGuid(), s_start);

        payment.Abandon(s_start.AddDays(1));
        var abandoned = payment.Abandoned;
        payment.Succeed("pi_1", s_start.AddDays(2));

        Assert.True(abandoned);
        Assert.Equal(PaymentFailureKind.Decline, payment.FailureKind);
        Assert.Equal(PaymentState.Succeeded, payment.State);
        Assert.False(payment.Abandoned);
    }
}
