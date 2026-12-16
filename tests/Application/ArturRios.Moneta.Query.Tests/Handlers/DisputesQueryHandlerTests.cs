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

/// <summary>UC-35 step 5: every member sees the seller's disputes, each with where to answer it (FR-RF-13).</summary>
public class DisputesQueryHandlerTests
{
    private static readonly DateTimeOffset s_now = new(2027, 3, 10, 12, 0, 0, TimeSpan.Zero);

    private readonly AsyncFakeRepository<Member, long> _members = new();
    private readonly AsyncFakeRepository<Dispute, long> _disputes = new();
    private readonly Guid _viewer = Guid.NewGuid();
    private readonly Seller _seller = Seller.Create("Alpha", "BR", s_now.AddYears(-1));
    private readonly Seller _other = Seller.Create("Beta", "BR", s_now.AddYears(-1));
    private long _nextId;

    public DisputesQueryHandlerTests() =>
        _members.CreateAsync(Member.Create(_seller, _viewer, "Vera", "vera@example.com", MemberRole.Viewer, s_now))
            .GetAwaiter().GetResult();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private DisputesQueryHandler Handler() =>
        new(new SellerAccess(_members, new AsyncFakeRepository<FormerMember, long>()), _disputes);

    private async Task<Dispute> DisputeAsync(DateTimeOffset openedAt, bool? won = null, Seller? seller = null)
    {
        var owner = seller ?? _seller;
        var person = Guid.NewGuid();
        var product = Product.Create(owner, "Pro", null, ProductKind.OneOff, person, s_now);
        var price = Price.Create(product, new PriceTerms(4_990, null, null, null, false), person, s_now);
        var checkout = Checkout.Open(Integration.Create(owner, "App", person, s_now), new CheckoutTerms(price, 1,
            null, null, "ada@example.com", null, new Dictionary<string, string>(), "https://app.example.com/ok",
            "https://app.example.com/back", s_now.AddHours(2)), s_now);
        checkout.SetCustomerDetails("ada@example.com", "Ada", "BR", null);
        var account = PaymentAccount.Connect(owner, "stripe", "creds", 1,
            new Dictionary<string, string> { ["publishable_key"] = "pk_live_abc" }, [PaymentMethodKind.Card], ["BRL"],
            person, s_now);
        var customer = Customer.Create(owner, "ada@example.com", "Ada", "BR", null, s_now);
        var payment = Payment.Start(Bill.ForCheckout(checkout, customer, s_now), account, Guid.NewGuid(), s_now);
        payment.Succeed($"pi_{++_nextId}", s_now.AddDays(-30));
        var dispute = Dispute.Open(payment, $"du_{_nextId}", openedAt);
        dispute.Id = _nextId;

        if (won is { } outcome)
        {
            dispute.Close(outcome, openedAt.AddDays(1));
        }

        await _disputes.CreateAsync(dispute, Token);

        return dispute;
    }

    private Task<DataOutput<DisputesQueryOutput?>> AskAsync(Guid? identity = null) =>
        Handler().HandleAsync(new DisputesQuery { SellerId = _seller.PublicId, IdentityId = identity ?? _viewer },
            Token);

    [UnitFact]
    public async Task GivenDisputes_WhenAViewerLists_ThenTheOpenOnesComeFirstThenTheNewestWithWhereToAnswer()
    {
        // Arrange
        var lost = await DisputeAsync(s_now.AddDays(-1), won: false);
        var olderOpen = await DisputeAsync(s_now.AddDays(-5));
        var newerOpen = await DisputeAsync(s_now.AddDays(-2));
        await DisputeAsync(s_now.AddDays(-1), seller: _other);

        // Act
        var output = await AskAsync();

        // Assert
        Assert.Equal([DisputeMessages.Retrieved], output.Messages);
        var disputes = output.Data!.Disputes;
        Assert.Equal([newerOpen.PublicId, olderOpen.PublicId, lost.PublicId], disputes.Select(x => x.Id));
        var first = disputes[0];
        Assert.Equal((DisputeState.Open, 4_990L, "BRL", "ada@example.com"),
            (first.State, first.Amount, first.Currency, first.CustomerEmail));
        Assert.Equal($"https://dashboard.stripe.com/disputes/{newerOpen.CompanyReference}", first.CompanyUrl);
        Assert.Equal((DisputeState.Lost, s_now), (disputes[2].State, disputes[2].ClosedAt));
        Assert.False(output.Data.More);
    }

    [UnitFact]
    public async Task GivenMoreDisputesThanTheLimit_WhenListed_ThenTheFirstOnesAreListedAndMoreIsSaid()
    {
        // Arrange
        for (var i = 0; i <= DisputesQueryHandler.Limit; i++)
        {
            await DisputeAsync(s_now.AddMinutes(-i));
        }

        // Act
        var output = await AskAsync();

        // Assert
        Assert.Equal(DisputesQueryHandler.Limit, output.Data!.Disputes.Count);
        Assert.True(output.Data.More);
    }

    [UnitFact]
    public async Task GivenSomeoneOutsideTheSeller_WhenTheyList_ThenTheSellerIsNotFound()
    {
        // Arrange
        await DisputeAsync(s_now.AddDays(-1));

        // Act
        var output = await AskAsync(Guid.NewGuid());

        // Assert
        Assert.Equal([SellerAccessMessages.NotFound], output.Errors);
    }
}
