using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Util.Test.Attributes;

namespace ArturRios.Moneta.Domain.Tests.Entities;

/// <summary>
///     UC-33: within 7 days of a payment the customer may have it refunded in full automatically (FR-RF-01); after
///     that, or for a manual Pix payment, they ask the seller (AF-01, AF-05).
/// </summary>
public class CustomerRefundTests
{
    private static readonly DateTimeOffset s_paid = new(2027, 3, 1, 12, 0, 0, TimeSpan.Zero);

    private static Payment Paid(bool manualPix = false, bool succeed = true)
    {
        var seller = Seller.Create("Shop", "BR", s_paid.AddYears(-1));
        var admin = Guid.NewGuid();
        var product = Product.Create(seller, "Pro", null, ProductKind.Plan, admin, s_paid);
        var price = Price.Create(product, new PriceTerms(5_000, null, PriceInterval.Monthly, null, false), admin,
            s_paid);
        var checkout = Checkout.Open(Integration.Create(seller, "App", admin, s_paid), new CheckoutTerms(price, 1,
            null, null, "ada@example.com", null, new Dictionary<string, string>(), "https://app.example.com/ok",
            "https://app.example.com/back", s_paid.AddHours(2)), s_paid);
        checkout.SetCustomerDetails("ada@example.com", "Ada", "BR", null);
        var customer = Customer.Create(seller, "ada@example.com", "Ada", "BR", null, s_paid);
        var bill = Bill.ForCheckout(checkout, customer, s_paid);
        var account = PaymentAccount.Connect(seller, "stripe", "creds", 1, new Dictionary<string, string>(),
            [PaymentMethodKind.Card], ["BRL"], admin, s_paid);
        var payment = manualPix
            ? new Payment
            {
                Bill = bill,
                Method = PaymentKind.Pix,
                IdempotencyKey = Guid.NewGuid(),
                Amount = bill.Total,
                Attempt = 1,
                CreatedAt = s_paid
            }
            : Payment.Start(bill, account, Guid.NewGuid(), s_paid);

        if (succeed)
        {
            payment.Succeed("pi_1", s_paid);
        }

        return payment;
    }

    [UnitTheory]
    [InlineData(0)]
    [InlineData(6)]
    public void GivenACardPaymentLessThan7DaysOld_WhenAsked_ThenItIsRefundedAutomatically(int days)
    {
        // Arrange
        var payment = Paid();

        // Act
        var option = payment.CustomerRefund(s_paid.AddDays(days).AddHours(23));

        // Assert
        Assert.Equal(CustomerRefundOption.Automatic, option);
    }

    [UnitFact]
    public void GivenACardPayment7DaysOld_WhenAsked_ThenTheCustomerAsksTheSeller()
    {
        // AF-01
        var payment = Paid();

        // Act
        var option = payment.CustomerRefund(s_paid.AddDays(7));

        // Assert
        Assert.Equal(CustomerRefundOption.AskSeller, option);
    }

    [UnitFact]
    public void GivenAManualPixPayment_WhenAsked_ThenTheCustomerAsksTheSeller()
    {
        // AF-05
        var payment = Paid(manualPix: true);

        // Act
        var option = payment.CustomerRefund(s_paid.AddDays(1));

        // Assert
        Assert.Equal(CustomerRefundOption.AskSeller, option);
    }

    [UnitFact]
    public void GivenADisputedPayment_WhenAsked_ThenNoRefundIsOffered()
    {
        // AF-02
        var payment = Paid();
        Dispute.Open(payment, "du_1", s_paid.AddDays(1));

        // Act
        var option = payment.CustomerRefund(s_paid.AddDays(2));

        // Assert
        Assert.Null(option);
    }

    [UnitFact]
    public void GivenARefundedPayment_WhenAsked_ThenNoRefundIsOffered()
    {
        // AF-03
        var payment = Paid();
        Refund.Start(payment, 1_000, RefundKind.Seller, "member", s_paid.AddDays(1));

        // Act
        var option = payment.CustomerRefund(s_paid.AddDays(2));

        // Assert
        Assert.Null(option);
    }

    [UnitFact]
    public void GivenOnlyAFailedRefund_WhenAsked_ThenItIsRefundedAutomatically()
    {
        // Arrange
        var payment = Paid();
        Refund.Start(payment, 5_000, RefundKind.Seller, "member", s_paid.AddDays(1)).Fail(s_paid.AddDays(1));

        // Act
        var option = payment.CustomerRefund(s_paid.AddDays(2));

        // Assert
        Assert.Equal(CustomerRefundOption.Automatic, option);
    }

    [UnitFact]
    public void GivenAPaymentNotSucceeded_WhenAsked_ThenNoRefundIsOffered()
    {
        // Arrange
        var payment = Paid(succeed: false);

        // Act
        var option = payment.CustomerRefund(s_paid.AddDays(1));

        // Assert
        Assert.Null(option);
    }
}
