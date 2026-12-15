using System.Text.Json;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Util.Test.Attributes;

namespace ArturRios.Moneta.Domain.Tests.Entities;

/// <summary>UC-36 steps 1 and 2: every paid bill gets a receipt, numbered in sequence within its seller (FR-IV-03).</summary>
public class ReceiptTests
{
    private static readonly DateTimeOffset s_start = new(2027, 3, 1, 12, 0, 0, TimeSpan.Zero);
    private readonly Seller _seller = Seller.Create("Shop", "BR", s_start.AddYears(-1));
    private readonly Customer _customer;

    public ReceiptTests()
    {
        _seller.TaxNumber = "11222333000181";
        _customer = Customer.Create(_seller, "ada@example.com", "Ada", "BR", null, s_start, "52998224725");
    }

    private (Bill Bill, Payment Payment) Paid(bool paid = true)
    {
        var admin = Guid.NewGuid();
        var product = Product.Create(_seller, "Pro", null, ProductKind.Plan, admin, s_start);
        var price = Price.Create(product, new PriceTerms(5_000, null, PriceInterval.Monthly, null, false), admin,
            s_start);
        var checkout = Checkout.Open(Integration.Create(_seller, "App", admin, s_start), new CheckoutTerms(price, 1,
            null, null, "ada@example.com", null, new Dictionary<string, string>(), "https://app.example.com/ok",
            "https://app.example.com/back", s_start.AddHours(2)), s_start);
        checkout.SetCustomerDetails("ada@example.com", "Ada", "BR", null);
        var bill = Bill.ForCheckout(checkout, _customer, s_start);
        var account = PaymentAccount.Connect(_seller, "stripe", "creds", 1, new Dictionary<string, string>(),
            [PaymentMethodKind.Card], ["BRL"], admin, s_start);
        var method = PaymentMethod.Card(_customer, account, "pm_1", "cus_1", "visa", "4242", 12, 2030, "BR", s_start);
        var payment = Payment.Charge(bill, method, 1, s_start);
        payment.Succeed("pi_1", s_start);

        if (paid)
        {
            bill.MarkPaid(s_start);
        }

        return (bill, payment);
    }

    [UnitFact]
    public void GivenTwoPaidBills_WhenTheirReceiptsAreIssued_ThenTheyAreNumberedInSequenceWithinTheSeller()
    {
        // Arrange
        var (first, _) = Paid();
        var (second, _) = Paid();

        // Act
        var one = Receipt.Issue(first, null, s_start.AddMinutes(1));
        var two = Receipt.Issue(second, null, s_start.AddMinutes(2));

        // Assert
        Assert.Equal((1L, 2L, 3L), (one.Number, two.Number, _seller.NextReceiptNumber));
        Assert.Equal((first, s_start.AddMinutes(1)), (one.Bill, one.IssuedAt));
        Assert.Same(one, first.Receipt);
    }

    [UnitFact]
    public void GivenAPaidBill_WhenItsReceiptIsIssued_ThenItKeepsTheSellersCustomersBillsAndPaymentsDataAsOfPayment()
    {
        // Arrange
        var (bill, payment) = Paid();

        // Act
        var receipt = Receipt.Issue(bill, payment, s_start);

        // Assert
        var content = receipt.Read();
        Assert.Equal(("Shop", "BR", "11222333000181"), (content.Seller.Name, content.Seller.Country,
            content.Seller.TaxNumber));
        Assert.Equal(("Ada", "ada@example.com", "BR", "52998224725"), (content.Customer.Name, content.Customer.Email,
            content.Customer.Country, content.Customer.TaxNumber));
        Assert.Equal((bill.PublicId, BillReason.Checkout, "BRL", 5_000L, s_start), (content.Bill.Id,
            content.Bill.Reason, content.Bill.Currency, content.Bill.Total, content.Bill.PaidAt));
        Assert.Equal(bill.Lines.Count, content.Bill.Lines.Count);
        Assert.Equal((PaymentKind.Card, "visa", "4242"), (content.Payment!.Method, content.Payment.CardBrand,
            content.Payment.CardLast4));
        Assert.Equal(JsonValueKind.Object, JsonDocument.Parse(receipt.Content).RootElement.ValueKind);
    }

    [UnitFact]
    public void GivenABillNotPaid_WhenItsReceiptIsIssued_ThenItThrows()
    {
        // Arrange
        var (open, _) = Paid(paid: false);

        // Act & Assert
        Assert.Throws<InvalidOperationException>(() => Receipt.Issue(open, null, s_start));
    }
}
