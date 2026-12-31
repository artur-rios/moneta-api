using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Util.Test.Attributes;

namespace ArturRios.Moneta.Domain.Tests.Entities;

public class ManualPixPaymentTests
{
    private const string Reference = "MP7K2M9QXT";

    private static readonly DateTimeOffset s_now = new(2026, 12, 31, 12, 0, 0, TimeSpan.Zero);
    private static readonly Guid s_owner = Guid.NewGuid();
    private readonly Seller _seller = Seller.Create("Shop", "BR", s_now);

    private Checkout Open(ProductKind kind = ProductKind.OneOff, int? trial = null)
    {
        var product = Product.Create(_seller, "Pro", null, kind, s_owner, s_now);
        var price = Price.Create(product, new PriceTerms(1000, 300, kind == ProductKind.Plan ? PriceInterval.Monthly : null,
            trial, false), s_owner, s_now);
        var checkout = Checkout.Open(Integration.Create(_seller, "App", s_owner, s_now), new CheckoutTerms(price, 1,
            null, null, "ada@example.com", null, new Dictionary<string, string>(), "https://app.example.com/ok",
            "https://app.example.com/back", s_now.AddHours(2)), s_now);
        checkout.SetCustomerDetails("ada@example.com", "Ada", "BR", null);

        return checkout;
    }

    private Customer Ada() => Customer.Create(_seller, "ada@example.com", "Ada", "BR", null, s_now);

    private Payment Pending(Checkout checkout)
    {
        var bill = Bill.ForCheckout(checkout, Ada(), s_now);
        var payment = Payment.ByManualPix(bill, Reference, s_now);
        checkout.Bills(bill);
        checkout.AwaitManualPix(payment.IdempotencyKey, Reference);

        return payment;
    }

    [UnitFact]
    public void GivenABill_WhenAManualPixPaymentStarts_ThenItIsPendingAtNoAccountUnderItsReference()
    {
        // Given
        var bill = Bill.ForCheckout(Open(), Ada(), s_now);

        // When
        var payment = Payment.ByManualPix(bill, Reference, s_now);

        // Then
        Assert.Equal((PaymentKind.ManualPix, PaymentState.Pending, 1000L, Reference, s_now),
            (payment.Method, payment.State, payment.Amount, payment.CompanyReference, payment.CreatedAt));
        Assert.Null(payment.PaymentAccount);
        Assert.Null(payment.ConfirmedBy);
        Assert.NotEqual(Guid.Empty, payment.IdempotencyKey);
        Assert.False(payment.ReturnOutsideMoneta);
    }

    [UnitFact]
    public void GivenAPendingManualPixPayment_WhenAMemberConfirmsIt_ThenItSucceededAndNamesThem()
    {
        // Given
        var payment = Pending(Open());

        // When
        payment.Confirm(s_owner, s_now.AddMinutes(5));

        // Then
        Assert.Equal((PaymentState.Succeeded, s_owner, s_now.AddMinutes(5)),
            (payment.State, payment.ConfirmedBy, payment.SettledAt));
        Assert.Null(payment.RefundDueAt);
        Assert.False(payment.ReturnOutsideMoneta);
    }

    [UnitFact]
    public void GivenAPendingManualPixPayment_WhenConfirmedAfterItsCheckoutEnded_ThenItSucceededAndIsOwedBack()
    {
        // Given
        var payment = Pending(Open());

        // When: FR-CK-31.
        payment.ConfirmLate(s_owner, s_now.AddHours(3));

        // Then
        Assert.Equal((PaymentState.Succeeded, s_owner, s_now.AddHours(3), s_now.AddHours(3)),
            (payment.State, payment.ConfirmedBy, payment.SettledAt, payment.RefundDueAt));
        Assert.True(payment.ReturnOutsideMoneta);
    }

    [UnitFact]
    public void GivenAPendingManualPixPayment_WhenAMemberRejectsIt_ThenItFailedAndNamesThem()
    {
        // Given
        var payment = Pending(Open());

        // When
        payment.Reject(s_owner, s_now.AddMinutes(5));

        // Then
        Assert.Equal((PaymentState.Failed, s_owner, s_now.AddMinutes(5), Payment.RejectedReason),
            (payment.State, payment.ConfirmedBy, payment.SettledAt, payment.FailureReason));
        Assert.Null(payment.FailureKind);
        Assert.False(payment.ReturnOutsideMoneta);
    }

    [UnitFact]
    public void GivenACardPaymentOwedBack_WhenAsked_ThenItIsNotReturnedOutsideMoneta()
    {
        // Given: a company's payment confirmed late is refunded by Moneta itself (FR-CK-30).
        var account = PaymentAccount.Connect(_seller, "fake", "creds", 1, new Dictionary<string, string>(),
            [PaymentMethodKind.Card], ["BRL"], s_owner, s_now);
        var payment = Payment.Start(Bill.ForCheckout(Open(), Ada(), s_now), account, Guid.NewGuid(), s_now);

        // When
        payment.SucceedLate("pi_1", s_now);

        // Then
        Assert.False(payment.ReturnOutsideMoneta);
    }

    [UnitTheory]
    [InlineData(PaymentState.Succeeded, false)]
    [InlineData(PaymentState.Succeeded, true)]
    [InlineData(PaymentState.Failed, false)]
    public void GivenAManualPixPayment_WhenItsConfirmationIsRecorded_ThenTheHistoryHasWhoAndBeforeAndAfter(
        PaymentState state, bool late)
    {
        // Given
        var payment = Pending(Open());

        if (state == PaymentState.Failed)
        {
            payment.Reject(s_owner, s_now);
        }
        else if (late)
        {
            payment.ConfirmLate(s_owner, s_now);
        }
        else
        {
            payment.Confirm(s_owner, s_now);
        }

        // When: FR-RP-04.
        payment.RecordSettlement(s_owner, s_now);

        // Then
        var entry = Assert.Single(_seller.Changes, x => x.RecordKind == ChangeRecordKind.ManualPixPayment);
        Assert.Equal((s_owner, payment.PublicId, s_now), (entry.Actor, entry.RecordId, entry.At));
        Assert.Equal("""{"state":"Pending"}""", entry.Before);
        Assert.Equal(
            $$"""{"state":"{{state}}","amount":1000,"currency":"BRL","reference":"{{Reference}}","returnOutsideMoneta":{{(late ? "true" : "false")}}}""",
            entry.After);
    }

    [UnitFact]
    public void GivenACheckoutWithCardFieldsLoaded_WhenItAwaitsManualPix_ThenItIsProcessingAtNoAccount()
    {
        // Given: the customer loaded a card's fields first, then chose Pix.
        var checkout = Open();
        var account = PaymentAccount.Connect(_seller, "fake", "creds", 1, new Dictionary<string, string>(),
            [PaymentMethodKind.Card], ["BRL"], s_owner, s_now);
        checkout.StartAttempt(account, Guid.NewGuid());
        var key = Guid.NewGuid();

        // When
        checkout.AwaitManualPix(key, Reference);

        // Then
        Assert.Equal((CheckoutState.Processing, key, Reference), (checkout.State, checkout.AttemptKey, checkout.ConfirmationId));
        Assert.Null(checkout.PaymentAccount);
        Assert.True(checkout.AwaitsManualPix);
        Assert.False(checkout.CanPay(s_now));
    }

    [UnitFact]
    public void GivenACheckoutAwaitingManualPix_WhenItsExpiryPasses_ThenItIsUnpaidAndEndsLikeAnyOther()
    {
        // Given
        var checkout = Open();
        Pending(checkout);

        // When
        var cancelable = checkout.CanCancel(checkout.ExpiresAt.AddSeconds(-1));
        var due = checkout.DueToExpire(checkout.ExpiresAt);
        checkout.Expire();

        // Then: FR-CK-21, its bill void, and it no longer waits.
        Assert.True(cancelable);
        Assert.True(due);
        Assert.Equal((CheckoutState.Expired, BillState.Void), (checkout.State, checkout.Bill!.State));
        Assert.False(checkout.AwaitsManualPix);
    }

    [UnitFact]
    public void GivenACheckoutWaitingOnACardsConfirmation_WhenAsked_ThenItDoesNotAwaitManualPix()
    {
        // Given
        var checkout = Open();
        var account = PaymentAccount.Connect(_seller, "fake", "creds", 1, new Dictionary<string, string>(),
            [PaymentMethodKind.Card], ["BRL"], s_owner, s_now);
        checkout.StartAttempt(account, Guid.NewGuid());

        // When
        checkout.AwaitCustomer("pi_secret");

        // Then
        Assert.False(checkout.AwaitsManualPix);
    }

    [UnitTheory]
    // A one-off product, or a plan with no trial: the total is due now.
    [InlineData(ProductKind.OneOff, null, false, true)]
    [InlineData(ProductKind.Plan, null, false, true)]
    // A plan's trial the customer can still have: nothing is due now.
    [InlineData(ProductKind.Plan, 14, false, false)]
    // A trial the customer already had: the first period is due now (FR-CK-25).
    [InlineData(ProductKind.Plan, 14, true, true)]
    public void GivenACheckout_WhenAskedWhetherItChargesNow_ThenOnlyATrialStillToHaveOrNoTotalSaysNo(ProductKind kind,
        int? trial, bool hadTrial, bool charges)
    {
        // Given
        var checkout = Open(kind, trial);
        var customer = Ada();

        if (hadTrial)
        {
            customer.RecordTrial(checkout.Price.Product.Id);
        }

        // When, Then
        Assert.Equal(charges, checkout.ChargesNow(customer));
    }
}
