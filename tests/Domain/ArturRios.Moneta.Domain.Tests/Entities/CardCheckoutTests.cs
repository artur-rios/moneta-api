using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Util.Test.Attributes;

namespace ArturRios.Moneta.Domain.Tests.Entities;

public class CardCheckoutTests
{
    private static readonly DateTimeOffset s_now = new(2026, 1, 31, 12, 0, 0, TimeSpan.Zero);
    private static readonly Guid s_admin = Guid.NewGuid();
    private readonly Seller _seller = Seller.Create("Shop", "BR", s_now);

    private Price PriceOf(ProductKind kind = ProductKind.Plan, long? brl = 1000, long? usd = 300, int? trial = null,
        bool perSeat = true, PriceInterval interval = PriceInterval.Monthly)
    {
        var product = Product.Create(_seller, "Pro", null, kind, s_admin, s_now);

        return Price.Create(product, new PriceTerms(brl, usd, kind == ProductKind.Plan ? interval : null,
            kind == ProductKind.Plan ? trial : null, kind == ProductKind.Plan && perSeat), s_admin, s_now);
    }

    private Coupon CouponOf(decimal? percent = null, long? amount = null, string? currency = null,
        CouponDuration duration = CouponDuration.Once, int? periods = null) => Coupon.Create(_seller,
        new CouponTerms("SAVE", percent, amount, currency, duration, periods, null, null), [], s_admin, s_now);

    private Checkout Open(Price price, int quantity = 1, Coupon? coupon = null) =>
        Checkout.Open(Integration.Create(_seller, "App", s_admin, s_now), new CheckoutTerms(price, quantity, coupon,
            null, "ada@example.com", "user-42", new Dictionary<string, string> { ["plan"] = "pro" },
            "https://app.example.com/ok", "https://app.example.com/back", s_now.AddHours(2)), s_now);

    [UnitTheory]
    [InlineData("BRL", 3, null, null, null, 3000, 0, 3000)]
    [InlineData("USD", 3, null, null, null, 900, 0, 900)]
    [InlineData("BRL", 1, 33.33, null, null, 1000, 333, 667)]
    [InlineData("BRL", 1, 12.35, null, null, 1000, 124, 876)]
    [InlineData("BRL", 2, null, 500L, "BRL", 2000, 500, 1500)]
    [InlineData("BRL", 1, null, 5000L, "BRL", 1000, 1000, 0)]
    [InlineData("USD", 1, 100.0, null, null, 300, 300, 0)]
    public void GivenAPriceAndACoupon_WhenTotalled_ThenTheDiscountRoundsHalfUpAndNeverPassesTheSubtotal(
        string currency, int quantity, double? percent, long? amount, string? couponCurrency, long subtotal,
        long discount, long total)
    {
        // Given
        var coupon = percent is null && amount is null
            ? null
            : CouponOf(percent is null ? null : (decimal)percent.Value, amount, couponCurrency);

        // When
        var totals = CheckoutTotals.For(PriceOf(), quantity, coupon, currency);

        // Then
        Assert.Equal((subtotal, discount, total), (totals!.Subtotal, totals.Discount, totals.Total));
    }

    [UnitFact]
    public void GivenAPriceWithoutAnAmountInTheCurrency_WhenTotalled_ThenThereIsNoTotal() =>
        Assert.Null(CheckoutTotals.For(PriceOf(usd: null), 1, null, "USD"));

    [UnitTheory]
    [InlineData("BR", "BRL", 1000)]
    [InlineData("US", "USD", 300)]
    [InlineData("PT", "USD", 300)]
    public void GivenABillingCountry_WhenTheCustomerGivesTheirDetails_ThenItSetsTheCurrencyAndTotal(string country,
        string currency, long total)
    {
        // Given
        var checkout = Open(PriceOf());

        // When
        var set = checkout.SetCustomerDetails("Ada@Example.com", "Ada", country, null);

        // Then
        Assert.True(set);
        // The app gave the email, so it stays as the app wrote it (FR-CK-36).
        Assert.Equal((currency, (long?)total, "ada@example.com", "Ada", country),
            (checkout.Currency, checkout.Total, checkout.Email, checkout.CustomerName, checkout.BillingCountry));
    }

    [UnitFact]
    public void GivenAPriceWithoutAmountInTheCountrysCurrency_WhenDetailsAreGiven_ThenNothingChanges()
    {
        // Given
        var checkout = Open(PriceOf(usd: null));

        // When
        var set = checkout.SetCustomerDetails("ada@example.com", "Ada", "US", null);

        // Then
        Assert.False(set);
        Assert.Null(checkout.Currency);
        Assert.Null(checkout.BillingCountry);
    }

    [UnitFact]
    public void GivenAFixedCouponInAnotherCurrency_WhenTheCountrySetsTheCurrency_ThenTheCouponIsDropped()
    {
        // Given
        var checkout = Open(PriceOf(), coupon: CouponOf(amount: 100, currency: "USD"));

        // When
        checkout.SetCustomerDetails("ada@example.com", "Ada", "BR", "529.982.247-25");

        // Then
        Assert.Null(checkout.Coupon);
        Assert.Equal(1000, checkout.Total);
        Assert.Equal("52998224725", checkout.TaxNumber);
    }

    [UnitFact]
    public void GivenACurrency_WhenACouponIsAppliedAndRemoved_ThenTheTotalFollows()
    {
        // Given
        var checkout = Open(PriceOf());
        checkout.SetCustomerDetails("ada@example.com", "Ada", "BR", null);

        // When
        checkout.ApplyCoupon(CouponOf(percent: 10));
        var discounted = checkout.Total;
        checkout.RemoveCoupon();

        // Then
        Assert.Equal((900L, 1000L), (discounted!.Value, checkout.Total!.Value));
    }

    [UnitTheory]
    [InlineData(CheckoutState.Open, 0, true, CheckoutState.Open)]
    [InlineData(CheckoutState.Failed, 0, true, CheckoutState.Failed)]
    [InlineData(CheckoutState.Open, 2, false, CheckoutState.Expired)]
    [InlineData(CheckoutState.Failed, 3, false, CheckoutState.Expired)]
    [InlineData(CheckoutState.Paid, 3, false, CheckoutState.Paid)]
    public void GivenAState_WhenReadAtSomeHour_ThenItCanBePaidOnlyOpenOrFailedBeforeItsExpiry(CheckoutState state,
        int hoursLater, bool payable, CheckoutState shown)
    {
        // Given
        var checkout = Open(PriceOf());
        checkout.SetCustomerDetails("ada@example.com", "Ada", "BR", null);

        if (state == CheckoutState.Failed)
        {
            checkout.Fail("card_declined");
        }
        else if (state == CheckoutState.Paid)
        {
            checkout.Paid(null, null);
        }

        // When, Then
        Assert.Equal((payable, shown), (checkout.CanPay(s_now.AddHours(hoursLater)),
            checkout.StateAt(s_now.AddHours(hoursLater))));
    }

    [UnitFact]
    public void GivenAnAttempt_WhenItNeedsTheCustomerThenFailsThenSucceeds_ThenTheCheckoutFollows()
    {
        // Given
        var checkout = Open(PriceOf());
        checkout.SetCustomerDetails("ada@example.com", "Ada", "BR", null);
        var account = PaymentAccount.Connect(_seller, "fake", "creds", 1, new Dictionary<string, string>(),
            [PaymentMethodKind.Card], ["BRL"], s_admin, s_now);
        var key = Guid.NewGuid();

        // When
        checkout.StartAttempt(account, key);
        checkout.AwaitCustomer("cc_1");
        var waiting = (checkout.State, checkout.ConfirmationId, checkout.AttemptKey);
        checkout.Fail("card_declined");
        var failed = (checkout.State, checkout.ConfirmationId, checkout.FailureCode);

        // Then
        Assert.Equal((CheckoutState.Processing, "cc_1", (Guid?)key), waiting);
        Assert.Equal((CheckoutState.Failed, (string?)null, "card_declined"), failed);
        Assert.Same(account, checkout.PaymentAccount);
    }

    [UnitFact]
    public void GivenAPlanWithoutTrial_WhenItsSubscriptionStarts_ThenItIsActiveForOnePeriodEndingOnTheLastDayOfAShortMonth()
    {
        // Given
        var price = PriceOf();
        var checkout = Open(price, 2, CouponOf(percent: 10, duration: CouponDuration.Repeating, periods: 3));
        checkout.SetCustomerDetails("ada@example.com", "Ada", "BR", null);
        var customer = Customer.Create(_seller, "ada@example.com", "Ada", "BR", "user-42", s_now);
        var method = Card(customer);

        // When
        var subscription = Subscription.Start(checkout, customer, method, trial: false, s_now);

        // Then
        Assert.Equal((SubscriptionState.Active, 2, "BRL", 31, s_now, new DateTimeOffset(2026, 2, 28, 12, 0, 0, TimeSpan.Zero)),
            (subscription.State, subscription.Quantity, subscription.Currency, subscription.AnchorDay,
                subscription.CurrentPeriodStart, subscription.CurrentPeriodEnd));
        Assert.Equal((int?)2, subscription.CouponPeriodsLeft);
        Assert.Same(method, subscription.DefaultMethod);
        Assert.Same(checkout.Integration, subscription.Integration);
        Assert.Equal(checkout.Metadata, subscription.Metadata);
        Assert.Null(subscription.TrialEnd);
    }

    [UnitFact]
    public void GivenAPlanWithATrial_WhenItsSubscriptionStartsInTrial_ThenItIsTrialingUntilTheTrialEndsAndRecordsTheTrial()
    {
        // Given
        var price = PriceOf(trial: 7, interval: PriceInterval.Yearly);
        var checkout = Open(price, coupon: CouponOf(percent: 10));
        checkout.SetCustomerDetails("ada@example.com", "Ada", "US", null);
        var customer = Customer.Create(_seller, "ada@example.com", "Ada", "US", null, s_now);
        price.Product.Id = 41;

        // When
        var subscription = Subscription.Start(checkout, customer, Card(customer), trial: true, s_now);

        // Then
        Assert.Equal((SubscriptionState.Trialing, s_now.AddDays(7), s_now.AddDays(7), 7),
            (subscription.State, subscription.TrialEnd!.Value, subscription.CurrentPeriodEnd, subscription.AnchorDay));
        Assert.Equal((int?)1, subscription.CouponPeriodsLeft);
        Assert.True(customer.HadTrialOf(41));
        Assert.False(customer.HadTrialOf(42));
    }

    [UnitTheory]
    [InlineData(CouponDuration.Once, null, 0)]
    [InlineData(CouponDuration.Forever, null, null)]
    public void GivenACouponDuration_WhenAPaidSubscriptionStarts_ThenThePeriodsLeftCountTheFirstBill(
        CouponDuration duration, int? periods, int? left)
    {
        // Given
        var checkout = Open(PriceOf(), coupon: CouponOf(percent: 10, duration: duration, periods: periods));
        checkout.SetCustomerDetails("ada@example.com", "Ada", "BR", null);
        var customer = Customer.Create(_seller, "ada@example.com", "Ada", "BR", null, s_now);

        // When
        var subscription = Subscription.Start(checkout, customer, Card(customer), trial: false, s_now);

        // Then
        Assert.Equal(left, subscription.CouponPeriodsLeft);
    }

    [UnitFact]
    public void GivenACheckoutWithADiscount_WhenItsBillIsMadeAndPaid_ThenItHasThePriceAndDiscountLines()
    {
        // Given
        var checkout = Open(PriceOf(), 3, CouponOf(percent: 10));
        checkout.SetCustomerDetails("ada@example.com", "Ada", "BR", null);
        var customer = Customer.Create(_seller, "ada@example.com", "Ada", "BR", null, s_now);

        // When
        var bill = Bill.ForCheckout(checkout, customer, s_now);
        bill.MarkPaid(s_now.AddMinutes(1));

        // Then
        Assert.Equal((BillReason.Checkout, "BRL", 2700L, BillState.Paid, s_now.AddMinutes(1)),
            (bill.Reason, bill.Currency, bill.Total, bill.State, bill.PaidAt!.Value));
        Assert.Equal([("Pro", 3, 3000L), ("SAVE", 1, -300L)],
            bill.Lines.Select(line => (line.Description, line.Quantity, line.Amount)));
        Assert.Equal((s_now, new DateTimeOffset(2026, 2, 28, 12, 0, 0, TimeSpan.Zero)),
            (bill.PeriodStart!.Value, bill.PeriodEnd!.Value));
    }

    [UnitFact]
    public void GivenAOneOffProduct_WhenItsBillIsMade_ThenItIsAOneOffBillWithoutPeriod()
    {
        // Given
        var checkout = Open(PriceOf(ProductKind.OneOff));
        checkout.SetCustomerDetails("ada@example.com", "Ada", "BR", null);

        // When
        var bill = Bill.ForCheckout(checkout, Customer.Create(_seller, "a@b.co", "A", "BR", null, s_now), s_now);

        // Then
        Assert.Equal((BillReason.OneOff, 1000L), (bill.Reason, bill.Total));
        Assert.Null(bill.PeriodStart);
        Assert.Single(bill.Lines);
    }

    [UnitFact]
    public void GivenAPendingPayment_WhenItSucceedsOrFails_ThenItKeepsTheCompanysReferenceAndTheReason()
    {
        // Given
        var checkout = Open(PriceOf());
        checkout.SetCustomerDetails("ada@example.com", "Ada", "BR", null);
        var bill = Bill.ForCheckout(checkout, Customer.Create(_seller, "a@b.co", "A", "BR", null, s_now), s_now);
        var account = PaymentAccount.Connect(_seller, "fake", "creds", 1, new Dictionary<string, string>(),
            [PaymentMethodKind.Card], ["BRL"], s_admin, s_now);
        var succeeded = Payment.Start(bill, account, Guid.NewGuid(), s_now);
        var failed = Payment.Start(bill, account, Guid.NewGuid(), s_now);

        // When
        succeeded.Succeed("pi_1", s_now.AddSeconds(3));
        failed.Fail(PaymentFailureKind.Decline, "card_declined", "pi_2", s_now.AddSeconds(3));

        // Then
        Assert.Equal((PaymentState.Succeeded, "pi_1", 1000L, PaymentKind.Card, 1),
            (succeeded.State, succeeded.CompanyReference, succeeded.Amount, succeeded.Method, succeeded.Attempt));
        Assert.Equal(s_now.AddSeconds(3), succeeded.SettledAt);
        Assert.Equal((PaymentState.Failed, PaymentFailureKind.Decline, "card_declined"),
            (failed.State, failed.FailureKind!.Value, failed.FailureReason));
    }

    private PaymentMethod Card(Customer customer) => PaymentMethod.Card(customer,
        PaymentAccount.Connect(_seller, "fake", "creds", 1, new Dictionary<string, string>(), [PaymentMethodKind.Card],
            ["BRL"], s_admin, s_now),
        "pm_1", "cus_1", "visa", "4242", 12, 2030, "US", s_now);

    [UnitFact]
    public void GivenASavedCard_WhenRecorded_ThenOnlyItsTokensAndPublicDetailsAreKept()
    {
        // Given
        var customer = Customer.Create(_seller, "a@b.co", "A", "BR", null, s_now);

        // When
        var card = Card(customer);

        // Then
        Assert.Equal((SavedMethodKind.Card, "pm_1", "cus_1", "visa", "4242", "2030-12", "US", SavedMethodState.Usable),
            (card.Kind, card.Token, card.CompanyCustomerToken, card.CardBrand, card.CardLast4, card.CardExpiry,
                card.CardIssuerCountry, card.State));
    }

    [UnitFact]
    public void GivenAnAccountThatFailedTwice_WhenItIsRecorded_ThenItIsKeptOnceAndOthersAreNot()
    {
        // Given
        var checkout = Open(PriceOf());
        checkout.SetCustomerDetails("ada@example.com", "Ada", "BR", null);
        var first = PaymentAccount.Connect(_seller, "fake", "creds", 1, new Dictionary<string, string>(),
            [PaymentMethodKind.Card], ["BRL"], s_admin, s_now);
        var second = PaymentAccount.Connect(_seller, "fake", "creds", 1, new Dictionary<string, string>(),
            [PaymentMethodKind.Card], ["BRL"], s_admin, s_now);
        first.Id = 7;
        second.Id = 8;

        // When
        checkout.AccountFailed(first);
        checkout.AccountFailed(first);

        // Then (FR-CK-10)
        Assert.Equal([7L], checkout.FailedAccountIds);
        Assert.Equal((true, false), (checkout.FailedAt(first), checkout.FailedAt(second)));
    }

    [UnitFact]
    public void GivenAPendingConfirmation_WhenTheCheckoutWaitsForIt_ThenItIsProcessingUntilReleased()
    {
        // Given
        var checkout = Open(PriceOf());

        // When
        checkout.Confirming("cc_1");
        var waiting = (checkout.State, checkout.ConfirmationId);
        checkout.Release();

        // Then
        Assert.Equal((CheckoutState.Processing, "cc_1"), waiting);
        Assert.Equal((CheckoutState.Open, null), (checkout.State, checkout.ConfirmationId));
    }

    [UnitFact]
    public void GivenANotification_WhenItIsAppliedAgain_ThenTheFirstTimeIsKept()
    {
        // Given
        var account = PaymentAccount.Connect(_seller, "fake", "creds", 1, new Dictionary<string, string>(),
            [PaymentMethodKind.Card], ["BRL"], s_admin, s_now);
        var notification = CompanyNotification.Receive(account, "evt_1", s_now);

        // When
        var unapplied = notification.AppliedAt;
        notification.Applied(s_now.AddMinutes(1));
        notification.Applied(s_now.AddMinutes(2));

        // Then (FR-GW-13)
        Assert.Null(unapplied);
        Assert.Equal(("evt_1", s_now, s_now.AddMinutes(1)),
            (notification.CompanyEventId, notification.ReceivedAt, notification.AppliedAt!.Value));
    }
}
