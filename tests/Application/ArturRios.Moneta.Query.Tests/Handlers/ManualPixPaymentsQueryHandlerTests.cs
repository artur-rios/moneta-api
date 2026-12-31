using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Query.Handlers;
using ArturRios.Moneta.Query.Input;
using ArturRios.Moneta.Query.Output;
using ArturRios.Moneta.Shared.Messages;
using ArturRios.Moneta.Shared.Sellers;
using ArturRios.Output;
using ArturRios.Util.Test.Attributes;
using ArturRios.Util.Test.Mock;

namespace ArturRios.Moneta.Query.Tests.Handlers;

/// <summary>UC-24 step 6: the seller area lists the manual Pix payments waiting for a member's answer (FR-CK-20).</summary>
public class ManualPixPaymentsQueryHandlerTests
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 31, 12, 0, 0, TimeSpan.Zero);

    private readonly AsyncFakeRepository<Member, long> _members = new();
    private readonly AsyncFakeRepository<Payment, long> _payments = new();
    private readonly AsyncFakeRepository<Checkout, long> _checkouts = new();
    private readonly Guid _viewer = Guid.NewGuid();
    private readonly Seller _seller = Seller.Create("Alpha", "BR", s_now.AddYears(-1));
    private readonly Seller _other = Seller.Create("Beta", "BR", s_now.AddYears(-1));
    private int _next;

    public ManualPixPaymentsQueryHandlerTests() =>
        _members.CreateAsync(Member.Create(_seller, _viewer, "Vera", "vera@example.com", MemberRole.Viewer, s_now))
            .GetAwaiter().GetResult();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private Task<DataOutput<ManualPixPaymentsQueryOutput?>> List(Guid? identity = null, Guid? sellerId = null) =>
        new ManualPixPaymentsQueryHandler(new SellerAccess(_members, new AsyncFakeRepository<FormerMember, long>()),
            _payments, _checkouts).HandleAsync(
            new ManualPixPaymentsQuery { SellerId = sellerId ?? _seller.PublicId, IdentityId = identity ?? _viewer },
            Token);

    /// <summary>A checkout the customer chose manual Pix on, <paramref name="minutesAgo" /> minutes ago.</summary>
    private async Task<(Checkout Checkout, Payment Payment)> WaitingAsync(int minutesAgo, Seller? seller = null,
        bool card = false)
    {
        var owner = seller ?? _seller;
        var person = Guid.NewGuid();
        var at = s_now.AddMinutes(-minutesAgo);
        var product = Product.Create(owner, "Pro", null, ProductKind.OneOff, person, at);
        var price = Price.Create(product, new PriceTerms(4_990, null, null, null, false), person, at);
        var checkout = Checkout.Open(Integration.Create(owner, "App", person, at), new CheckoutTerms(price, 1, null,
            null, "ada@example.com", null, new Dictionary<string, string>(), "https://app.example.com/ok",
            "https://app.example.com/back", at.AddHours(2)), at);
        checkout.SetCustomerDetails("ada@example.com", "Ada", "BR", null);
        var customer = Customer.Create(owner, "ada@example.com", "Ada", "BR", null, at);
        var bill = Bill.ForCheckout(checkout, customer, at);
        var reference = $"REF{++_next:D7}";
        var payment = card
            ? Payment.Start(bill, PaymentAccount.Connect(owner, "fake", "creds", 1, new Dictionary<string, string>(),
                [PaymentMethodKind.Card], ["BRL"], person, at), Guid.NewGuid(), at)
            : Payment.ByManualPix(bill, reference, at);
        checkout.Resolve(customer);

        if (card)
        {
            checkout.Process();
        }
        else
        {
            checkout.AwaitManualPix(payment.IdempotencyKey, reference);
        }

        checkout.Bills(bill);
        await _checkouts.CreateAsync(checkout, Token);
        await _payments.CreateAsync(payment, Token);

        return (checkout, payment);
    }

    [UnitFact]
    public async Task GivenPendingManualPixPayments_WhenAViewerListsThem_ThenTheyAreShownOldestFirstWithWhatFindsTheMoney()
    {
        // Given
        var (_, newer) = await WaitingAsync(5);
        var (checkout, older) = await WaitingAsync(50);

        // When
        var result = await List();

        // Then
        Assert.True(result.Success, string.Join(", ", result.Errors));
        Assert.Equal([ManualPixPaymentMessages.Retrieved], result.Messages);
        Assert.False(result.Data!.More);
        Assert.Equal([older.PublicId, newer.PublicId], result.Data.Payments.Select(x => x.Id));
        var first = result.Data.Payments[0];
        Assert.Equal((4_990L, "BRL", older.CompanyReference, PaymentState.Pending, s_now.AddMinutes(-50)),
            (first.Amount, first.Currency, first.Reference, first.State, first.CreatedAt));
        Assert.Equal((older.Bill.Customer.PublicId, "Ada", "ada@example.com", "Pro"),
            (first.CustomerId, first.CustomerName, first.CustomerEmail, first.ProductName));
        Assert.Equal((CheckoutState.Processing, checkout.ExpiresAt, false),
            (first.CheckoutState!.Value, first.CheckoutExpiresAt!.Value, first.ReturnOutsideMoneta));
        Assert.Null(first.SettledAt);
    }

    [UnitFact]
    public async Task GivenPaymentsThatAreNotWaiting_WhenListed_ThenOnlyThePendingManualPixOnesOfTheSellerAreShown()
    {
        // Given
        var (_, waiting) = await WaitingAsync(10);
        var (_, confirmed) = await WaitingAsync(20);
        confirmed.Confirm(Guid.NewGuid(), s_now);
        var (_, rejected) = await WaitingAsync(30);
        rejected.Reject(Guid.NewGuid(), s_now);
        await WaitingAsync(40, card: true);
        await WaitingAsync(50, _other);

        // When
        var result = await List();

        // Then
        Assert.Equal([waiting.PublicId], result.Data!.Payments.Select(x => x.Id));
    }

    [UnitTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task GivenAPendingPaymentWhoseCheckoutEnded_WhenListed_ThenItIsStillShownWithTheCheckoutsState(
        bool expired)
    {
        // Given: AF-06. Confirming it will record a payment that paid for nothing.
        var (checkout, payment) = await WaitingAsync(180);

        if (expired)
        {
            checkout.Expire();
        }
        else
        {
            checkout.Cancel();
        }

        // When
        var result = await List();

        // Then
        var listed = Assert.Single(result.Data!.Payments);
        Assert.Equal((payment.PublicId, PaymentState.Pending, expired ? CheckoutState.Expired : CheckoutState.Canceled),
            (listed.Id, listed.State, listed.CheckoutState!.Value));
    }

    [UnitFact]
    public async Task GivenASuspendedSeller_WhenAMemberListsThePayments_ThenTheyAreStillRead()
    {
        // Given: FR-PL-14 keeps reading; AF-07 refuses only the confirmation.
        await WaitingAsync(10);
        _seller.ChangeState(SellerState.Suspended, Guid.NewGuid(), s_now);

        // When
        var result = await List();

        // Then
        Assert.True(result.Success, string.Join(", ", result.Errors));
        Assert.Single(result.Data!.Payments);
    }

    [UnitFact]
    public async Task GivenSomeoneWhoIsNoMember_WhenTheyListThePayments_ThenTheSellerIsNotFound()
    {
        // Given
        await WaitingAsync(10);

        // When
        var stranger = await List(Guid.NewGuid());
        var otherSeller = await List(sellerId: _other.PublicId);

        // Then
        Assert.Equal([SellerAccessMessages.NotFound], stranger.Errors);
        Assert.Equal([SellerAccessMessages.NotFound], otherSeller.Errors);
        Assert.Null(stranger.Data);
    }

    [UnitFact]
    public async Task GivenMorePendingPaymentsThanTheLimit_WhenListed_ThenTheOldestAreShownAndMoreIsSaid()
    {
        // Given
        for (var i = 0; i <= ManualPixPaymentsQueryHandler.Limit; i++)
        {
            await WaitingAsync(i);
        }

        // When
        var result = await List();

        // Then
        Assert.Equal(ManualPixPaymentsQueryHandler.Limit, result.Data!.Payments.Count);
        Assert.True(result.Data.More);
        Assert.Equal(s_now.AddMinutes(-ManualPixPaymentsQueryHandler.Limit), result.Data.Payments[0].CreatedAt);
    }
}
