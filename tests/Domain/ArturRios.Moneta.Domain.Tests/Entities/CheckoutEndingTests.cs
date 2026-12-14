using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Util.Test.Attributes;

namespace ArturRios.Moneta.Domain.Tests.Entities;

/// <summary>UC-25: when a checkout expires or is canceled, and what ending it leaves.</summary>
public class CheckoutEndingTests
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 14, 12, 0, 0, TimeSpan.Zero);
    private static readonly Guid s_admin = Guid.NewGuid();
    private readonly Seller _seller = Seller.Create("Shop", "BR", s_now);

    private Checkout Open()
    {
        var product = Product.Create(_seller, "Pro", null, ProductKind.Plan, s_admin, s_now);
        var price = Price.Create(product, new PriceTerms(1000, 300, PriceInterval.Monthly, null, false), s_admin,
            s_now);
        var checkout = Checkout.Open(Integration.Create(_seller, "App", s_admin, s_now), new CheckoutTerms(price, 1,
                null, null, "ada@example.com", "user-42", new Dictionary<string, string>(),
                "https://app.example.com/ok", "https://app.example.com/back", s_now.AddHours(2)), s_now);
        checkout.SetCustomerDetails("ada@example.com", "Ada", "BR", null);

        return checkout;
    }

    private static Checkout In(Checkout checkout, string state)
    {
        switch (state)
        {
            case "Failed":
                checkout.Fail("card_declined");
                break;
            case "WaitingOnTheCustomer":
                checkout.AwaitCustomer("pi_secret");
                break;
            case "OutcomeUnknown":
                checkout.Process();
                break;
            case "Paid":
                checkout.Paid(null, null);
                break;
            case "Expired":
                checkout.Expire();
                break;
            case "Canceled":
                checkout.Cancel();
                break;
        }

        return checkout;
    }

    [UnitTheory]
    [InlineData("Open", true)]
    [InlineData("Failed", true)]
    [InlineData("WaitingOnTheCustomer", true)]
    [InlineData("OutcomeUnknown", false)]
    [InlineData("Paid", false)]
    [InlineData("Expired", false)]
    [InlineData("Canceled", false)]
    public void GivenACheckoutInAState_WhenItsExpiryPasses_ThenOnlyAnUnpaidOneIsDueToExpire(string state, bool due)
    {
        // Given
        var checkout = In(Open(), state);

        // When
        var before = checkout.DueToExpire(checkout.ExpiresAt.AddSeconds(-1));
        var at = checkout.DueToExpire(checkout.ExpiresAt);

        // Then (FR-CK-28; an unknown outcome is settled first, by AF-16)
        Assert.Equal((false, due), (before, at));
    }

    [UnitTheory]
    [InlineData("Open", true)]
    [InlineData("Failed", true)]
    [InlineData("WaitingOnTheCustomer", true)]
    [InlineData("OutcomeUnknown", false)]
    [InlineData("Paid", false)]
    [InlineData("Expired", false)]
    [InlineData("Canceled", false)]
    public void GivenACheckoutInAState_WhenTheAppAsksToCancelIt_ThenOnlyAnUnpaidOneBeforeItsExpiryCan(string state,
        bool open)
    {
        // Given
        var checkout = In(Open(), state);

        // When
        var before = checkout.CanCancel(checkout.ExpiresAt.AddSeconds(-1));
        var at = checkout.CanCancel(checkout.ExpiresAt);

        // Then (FR-CK-29, AF-03)
        Assert.Equal((open, false), (before, at));
    }

    [UnitTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void GivenACheckoutWaitingOnTheCustomersBank_WhenItEnds_ThenItsAttemptAndOpenBillEnd(bool expire)
    {
        // Given
        var checkout = Open();
        var customer = Customer.Create(_seller, "ada@example.com", "Ada", "BR", null, s_now);
        var bill = Bill.ForCheckout(checkout, customer, s_now);
        checkout.Bills(bill);
        checkout.StartAttempt(PaymentAccount.Connect(_seller, "fake", "creds", 1, new Dictionary<string, string>(),
            [PaymentMethodKind.Card], ["BRL"], s_admin, s_now), Guid.NewGuid());
        checkout.AwaitCustomer("pi_secret");

        // When
        if (expire)
        {
            checkout.Expire();
        }
        else
        {
            checkout.Cancel();
        }

        // Then
        Assert.Equal(expire ? CheckoutState.Expired : CheckoutState.Canceled, checkout.State);
        Assert.Equal((null, null), (checkout.ConfirmationId, checkout.AttemptKey));
        Assert.Equal(BillState.Void, bill.State);
        Assert.Same(bill, checkout.Bill);
    }

    [UnitFact]
    public void GivenAPaymentConfirmedAfterItsCheckoutEnded_WhenItIsRecorded_ThenItSucceedsOwingARefund()
    {
        // Given
        var checkout = Open();
        var customer = Customer.Create(_seller, "ada@example.com", "Ada", "BR", null, s_now);
        var payment = Payment.Start(Bill.ForCheckout(checkout, customer, s_now), PaymentAccount.Connect(_seller,
            "fake", "creds", 1, new Dictionary<string, string>(), [PaymentMethodKind.Card], ["BRL"], s_admin, s_now),
            Guid.NewGuid(), s_now);

        // When
        payment.SucceedLate("pi_1", s_now.AddHours(3));

        // Then (FR-CK-30: the refund itself is made by UC-34's automatic refunds)
        Assert.Equal((PaymentState.Succeeded, "pi_1", s_now.AddHours(3), s_now.AddHours(3)),
            (payment.State, payment.CompanyReference, payment.SettledAt!.Value, payment.RefundDueAt!.Value));
    }
}
