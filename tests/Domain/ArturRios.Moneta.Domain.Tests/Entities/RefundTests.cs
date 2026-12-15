using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Util.Test.Attributes;

namespace ArturRios.Moneta.Domain.Tests.Entities;

/// <summary>UC-33, UC-34: a payment is refunded, in full or in part, up to what remains (FR-RF-05, FR-RF-08).</summary>
public class RefundTests
{
    private static readonly DateTimeOffset s_start = new(2027, 3, 1, 12, 0, 0, TimeSpan.Zero);

    private static Payment Paid(long amount = 5_000)
    {
        var seller = Seller.Create("Shop", "BR", s_start.AddYears(-1));
        var admin = Guid.NewGuid();
        var product = Product.Create(seller, "Pro", null, ProductKind.Plan, admin, s_start);
        var price = Price.Create(product, new PriceTerms(amount, null, PriceInterval.Monthly, null, false), admin,
            s_start);
        var checkout = Checkout.Open(Integration.Create(seller, "App", admin, s_start), new CheckoutTerms(price, 1,
            null, null, "ada@example.com", null, new Dictionary<string, string>(), "https://app.example.com/ok",
            "https://app.example.com/back", s_start.AddHours(2)), s_start);
        checkout.SetCustomerDetails("ada@example.com", "Ada", "BR", null);
        var customer = Customer.Create(seller, "ada@example.com", "Ada", "BR", null, s_start);
        var account = PaymentAccount.Connect(seller, "stripe", "creds", 1, new Dictionary<string, string>(),
            [PaymentMethodKind.Card], ["BRL"], admin, s_start);
        var payment = Payment.Start(Bill.ForCheckout(checkout, customer, s_start), account, Guid.NewGuid(), s_start);
        payment.Succeed("pi_1", s_start);

        return payment;
    }

    [UnitFact]
    public void GivenAPaymentRefundedInPart_WhenAsked_ThenWhatRemainsIsTheRest()
    {
        // Arrange
        var payment = Paid();

        // Act
        var refund = Refund.Start(payment, 1_500, RefundKind.Seller, "member", s_start);

        // Assert
        Assert.Equal(3_500, payment.Refundable);
        Assert.Equal((RefundState.Pending, 1_500L, RefundKind.Seller), (refund.State, refund.Amount, refund.Kind));
        Assert.NotEqual(Guid.Empty, refund.IdempotencyKey);
    }

    [UnitFact]
    public void GivenAFailedRefund_WhenAsked_ThenItsAmountMayBeRefundedAgain()
    {
        // Arrange
        var payment = Paid();
        var refund = Refund.Start(payment, 5_000, RefundKind.Seller, "member", s_start);

        // Act
        refund.Fail(s_start);

        // Assert
        Assert.Equal(5_000, payment.Refundable);
    }

    [UnitFact]
    public void GivenAPaymentNotSucceeded_WhenAsked_ThenNothingIsRefundable()
    {
        // Arrange
        var payment = Paid();
        payment.Fail(PaymentFailureKind.Decline, "card_declined", "pi_1", s_start);

        // Act & Assert
        Assert.Equal(0, payment.Refundable);
    }

    [UnitTheory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(5_001)]
    public void GivenAnAmountOutsideWhatRemains_WhenARefundStarts_ThenItThrows(long amount)
    {
        // Arrange
        var payment = Paid();

        // Act & Assert
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            Refund.Start(payment, amount, RefundKind.Seller, "member", s_start));
    }

    [UnitFact]
    public void GivenAPendingRefund_WhenItSucceeds_ThenItIsSettledOnce()
    {
        // Arrange
        var refund = Refund.Start(Paid(), 5_000, RefundKind.Automatic, Refund.ByCustomer, s_start);

        // Act
        var first = refund.Succeed(s_start.AddMinutes(1));
        var again = refund.Succeed(s_start.AddMinutes(2));

        // Assert
        Assert.Equal((true, false), (first, again));
        Assert.Equal((RefundState.Succeeded, s_start.AddMinutes(1)), (refund.State, refund.SettledAt));
    }

    [UnitFact]
    public void GivenASucceededRefund_WhenTheCompanyFailsItLater_ThenItIsFailed()
    {
        // Arrange
        var refund = Refund.Start(Paid(), 5_000, RefundKind.Automatic, Refund.ByCustomer, s_start);
        refund.Succeed(s_start);

        // Act
        var failed = refund.Fail(s_start.AddMinutes(3));

        // Assert
        Assert.True(failed);
        Assert.Equal(RefundState.Failed, refund.State);
    }

    [UnitFact]
    public void GivenAFailedRefund_WhenASuccessArrivesLate_ThenItStaysFailed()
    {
        // Arrange
        var refund = Refund.Start(Paid(), 5_000, RefundKind.Automatic, Refund.ByApi, s_start);
        refund.Fail(s_start);

        // Act
        var succeeded = refund.Succeed(s_start.AddMinutes(1));
        var failedAgain = refund.Fail(s_start.AddMinutes(2));

        // Assert
        Assert.Equal((false, false), (succeeded, failedAgain));
        Assert.Equal(RefundState.Failed, refund.State);
    }

    [UnitTheory]
    [InlineData(PaymentKind.Pix, 90, false)]
    [InlineData(PaymentKind.Pix, 91, true)]
    [InlineData(PaymentKind.Card, 400, false)]
    public void GivenAPaymentsKindAndAge_WhenAsked_ThenItIsPastTheRefundLimitOnlyAsPixAfter90Days(PaymentKind kind,
        int days, bool past)
    {
        // Arrange
        var paid = Paid();
        var payment = new Payment
        {
            Bill = paid.Bill,
            Method = kind,
            Amount = paid.Amount,
            IdempotencyKey = Guid.NewGuid(),
            CreatedAt = s_start
        };
        payment.Succeed("pi_2", s_start);

        // Act & Assert
        Assert.Equal(past, payment.PastRefundLimit(s_start.AddDays(days)));
    }

    [UnitFact]
    public void GivenTheCompanysId_WhenItIsGivenTwice_ThenTheFirstIsKept()
    {
        // Arrange
        var refund = Refund.Start(Paid(), 5_000, RefundKind.Seller, "member", s_start);

        // Act
        refund.Reference("re_1");
        refund.Reference("re_2");

        // Assert
        Assert.Equal("re_1", refund.CompanyReference);
    }
}
