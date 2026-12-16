using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Util.Test.Attributes;

namespace ArturRios.Moneta.Domain.Tests.Entities;

/// <summary>UC-35: a dispute a company reports is recorded Open, then Won or Lost (FR-RF-09, FR-RF-11, FR-RF-13).</summary>
public class DisputeTests
{
    private static readonly DateTimeOffset s_start = new(2027, 3, 1, 12, 0, 0, TimeSpan.Zero);

    private static Payment Paid(string publishableKey = "pk_live_abc", string company = "stripe")
    {
        var seller = Seller.Create("Shop", "BR", s_start.AddYears(-1));
        var admin = Guid.NewGuid();
        var product = Product.Create(seller, "Pro", null, ProductKind.Plan, admin, s_start);
        var price = Price.Create(product, new PriceTerms(4_990, null, PriceInterval.Monthly, null, false), admin,
            s_start);
        var checkout = Checkout.Open(Integration.Create(seller, "App", admin, s_start), new CheckoutTerms(price, 1,
            null, null, "ada@example.com", null, new Dictionary<string, string>(), "https://app.example.com/ok",
            "https://app.example.com/back", s_start.AddHours(2)), s_start);
        checkout.SetCustomerDetails("ada@example.com", "Ada", "BR", null);
        var customer = Customer.Create(seller, "ada@example.com", "Ada", "BR", null, s_start);
        var account = PaymentAccount.Connect(seller, company, "creds", 1,
            new Dictionary<string, string> { ["publishable_key"] = publishableKey }, [PaymentMethodKind.Card],
            ["BRL"], admin, s_start);
        var payment = Payment.Start(Bill.ForCheckout(checkout, customer, s_start), account, Guid.NewGuid(), s_start);
        payment.Succeed("pi_1", s_start);

        return payment;
    }

    [UnitFact]
    public void GivenASucceededPayment_WhenADisputeOpens_ThenItIsOpenForThePaymentsAmount()
    {
        // Arrange
        var payment = Paid();

        // Act
        var dispute = Dispute.Open(payment, "du_1", s_start.AddDays(1));

        // Assert
        Assert.Equal((DisputeState.Open, 4_990L, "du_1"), (dispute.State, dispute.Amount, dispute.CompanyReference));
        Assert.Equal(s_start.AddDays(1), dispute.OpenedAt);
        Assert.Null(dispute.ClosedAt);
        Assert.Same(dispute, payment.Dispute);
        Assert.True(payment.HasOpenDispute);
    }

    [UnitTheory]
    [InlineData(true, DisputeState.Won)]
    [InlineData(false, DisputeState.Lost)]
    public void GivenAnOpenDispute_WhenItsOutcomeArrives_ThenItIsWonOrLost(bool won, DisputeState state)
    {
        // Arrange
        var payment = Paid();
        var dispute = Dispute.Open(payment, "du_1", s_start);

        // Act
        var changed = dispute.Close(won, s_start.AddDays(20));

        // Assert
        Assert.True(changed);
        Assert.Equal(state, dispute.State);
        Assert.Equal(s_start.AddDays(20), dispute.ClosedAt);
        Assert.False(payment.HasOpenDispute);
    }

    [UnitFact]
    public void GivenAClosedDispute_WhenAnotherOutcomeArrives_ThenNothingChanges()
    {
        // Arrange
        var dispute = Dispute.Open(Paid(), "du_1", s_start);
        dispute.Close(false, s_start.AddDays(20));

        // Act
        var changed = dispute.Close(true, s_start.AddDays(21));

        // Assert
        Assert.False(changed);
        Assert.Equal((DisputeState.Lost, s_start.AddDays(20)), (dispute.State, dispute.ClosedAt));
    }

    [UnitTheory]
    [InlineData("pk_live_abc", "stripe", "https://dashboard.stripe.com/disputes/du_1")]
    [InlineData("pk_test_abc", "stripe", "https://dashboard.stripe.com/test/disputes/du_1")]
    [InlineData("pk_live_abc", "paypal", null)]
    public void GivenAnAccount_WhenADisputeOpens_ThenItsLinkIsWhereTheCompanyAnswersIt(string publishableKey,
        string company, string? url)
    {
        // Arrange
        var payment = Paid(publishableKey, company);

        // Act
        var dispute = Dispute.Open(payment, "du_1", s_start);

        // Assert
        Assert.Equal(url, dispute.CompanyUrl);
    }
}
