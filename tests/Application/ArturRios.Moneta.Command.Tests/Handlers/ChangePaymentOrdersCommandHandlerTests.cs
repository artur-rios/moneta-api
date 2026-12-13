using ArturRios.Moneta.Command.Handlers;
using ArturRios.Moneta.Command.Input;
using ArturRios.Moneta.Command.Tests.Support;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Shared.Messages;
using ArturRios.Moneta.Shared.Payments;
using ArturRios.Moneta.Shared.Sellers;
using ArturRios.Util.Test.Attributes;
using ArturRios.Util.Test.Mock;
using Microsoft.Extensions.Time.Testing;

namespace ArturRios.Moneta.Command.Tests.Handlers;

public class ChangePaymentOrdersCommandHandlerTests
{
    private const PaymentMethodKind Card = PaymentMethodKind.Card;
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 12, 13, 12, 0, 0, TimeSpan.Zero));
    private readonly AsyncFakeRepository<Member, long> _members = new();
    private readonly AsyncFakeRepository<PaymentAccount, long> _accounts = new();
    private readonly AsyncFakeRepository<PaymentOrderEntry, long> _entries = new();
    private readonly TestOrders _orders = new();
    private readonly Guid _person = Guid.NewGuid();
    private readonly Seller _seller;
    private readonly PaymentAccount _stripe;
    private readonly PaymentAccount _local;

    public ChangePaymentOrdersCommandHandlerTests()
    {
        _seller = Seller.Create("Alpha", "BR", _clock.GetUtcNow().AddDays(-30));
        _stripe = Connect(_seller, "stripe", "BRL", "USD");
        _local = Connect(_seller, "local", "BRL");
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private PaymentAccount Connect(Seller seller, string company, params string[] currencies)
    {
        var account = PaymentAccount.Connect(seller, company, "v1:x", 1, new Dictionary<string, string>(), [Card],
            currencies, _person, _clock.GetUtcNow());
        _accounts.CreateAsync(account, Token).GetAwaiter().GetResult();
        var existing = _entries.Query().Where(x => x.PaymentAccount.Seller == seller).ToList();

        foreach (var entry in PaymentOrders.Append(account, existing))
        {
            _entries.CreateAsync(entry, Token).GetAwaiter().GetResult();
        }

        return account;
    }

    private ChangePaymentOrdersCommandHandler Handler() =>
        new(new SellerAccess(_members, new AsyncFakeRepository<FormerMember, long>()), _accounts, _entries, _orders,
            _clock);

    private async Task MemberAsync(MemberRole role = MemberRole.Owner) =>
        await _members.CreateAsync(Member.Create(_seller, _person, "Ada", "ada@example.com", role,
            _clock.GetUtcNow()), Token);

    private ChangePaymentOrdersCommand Command(params PaymentOrderInput[] orders) => new()
    {
        Orders = [.. orders],
        SellerId = _seller.PublicId,
        ActingIdentityId = _person
    };

    private static PaymentOrderInput Order(string currency, params Guid[] accounts) =>
        new() { Method = Card, Currency = currency, Accounts = [.. accounts] };

    [UnitFact]
    public async Task GivenAnOwner_WhenTheyPutTheLocalAccountFirstInBrl_ThenTheOrderIsSavedAndEveryOrderAnswered()
    {
        // Given
        await MemberAsync();

        // When
        var result = await Handler().HandleAsync(Command(Order("brl", _local.PublicId, _stripe.PublicId)), Token);

        // Then
        Assert.True(result.Success, string.Join(", ", result.Errors));
        Assert.Equal([PaymentOrderMessages.Saved], result.Messages);
        var saved = Assert.Single(_orders.Saved);
        Assert.Equal((Card, "BRL"), (saved.Method, saved.Currency));
        Assert.Equal([_local.PublicId, _stripe.PublicId], saved.Accounts);
        Assert.Collection(result.Data!.Orders,
            order =>
            {
                Assert.Equal("BRL", order.Currency);
                Assert.Equal(["local", "stripe"], order.Accounts.Select(x => x.Company));
            },
            order =>
            {
                Assert.Equal("USD", order.Currency);
                Assert.Equal(["stripe"], order.Accounts.Select(x => x.Company));
            });
    }

    [UnitTheory]
    [InlineData(MemberRole.Admin)]
    [InlineData(MemberRole.Viewer)]
    public async Task GivenAnAdminOrViewer_WhenTheyChangeAnOrder_ThenTheyAreRefused(MemberRole role)
    {
        // Given
        await MemberAsync(role);

        // When
        var result = await Handler().HandleAsync(Command(Order("BRL", _local.PublicId, _stripe.PublicId)), Token);

        // Then
        Assert.Equal([SellerAccessMessages.RoleForbids], result.Errors);
        Assert.Empty(_orders.Saved);
    }

    [UnitFact]
    public async Task GivenASuspendedSeller_WhenItsOwnerChangesAnOrder_ThenTheyAreRefused()
    {
        // Given
        _seller.State = SellerState.Suspended;
        await MemberAsync();

        // When
        var result = await Handler().HandleAsync(Command(Order("BRL", _local.PublicId, _stripe.PublicId)), Token);

        // Then
        Assert.Equal([SellerAccessMessages.Suspended], result.Errors);
    }

    [UnitFact]
    public async Task GivenNoOrders_WhenAnOwnerSaves_ThenTheyAreAskedForOne()
    {
        // Given
        await MemberAsync();

        // When
        var result = await Handler().HandleAsync(Command(), Token);

        // Then
        Assert.Equal([PaymentOrderMessages.OrdersRequired], result.Errors);
    }

    [UnitFact]
    public async Task GivenAnOrderTheReleaseDoesNotKeepAndOneGivenTwice_WhenAnOwnerSaves_ThenEachIsNamed()
    {
        // Given
        await MemberAsync();

        // When
        var result = await Handler().HandleAsync(Command(
            new PaymentOrderInput { Method = PaymentMethodKind.Pix, Currency = "BRL", Accounts = [] },
            Order("EUR"), Order("USD", _stripe.PublicId), Order("usd", _stripe.PublicId)), Token);

        // Then
        Assert.Equal(
        [
            PaymentOrderMessages.OrderUnknown(PaymentMethodKind.Pix, "BRL"),
            PaymentOrderMessages.OrderUnknown(Card, "EUR"),
            PaymentOrderMessages.OrderRepeated(Card, "USD")
        ], result.Errors);
        Assert.Empty(_orders.Saved);
    }

    [UnitFact]
    public async Task GivenAnAccountThatCannotServeUsd_WhenAnOwnerPutsItInTheUsdOrder_ThenItIsNamed()
    {
        // Given
        await MemberAsync();

        // When
        var result = await Handler().HandleAsync(Command(Order("USD", _local.PublicId, _stripe.PublicId)), Token);

        // Then
        Assert.Equal([PaymentOrderMessages.AccountCannotServe(Card, "USD", "local")], result.Errors);
        Assert.Empty(_orders.Saved);
    }

    [UnitFact]
    public async Task GivenAnOrderWithAnUnknownAccountAnotherSellersAndOneLeftOut_WhenAnOwnerSaves_ThenEachIsNamed()
    {
        // Given
        await MemberAsync();
        var elsewhere = Connect(Seller.Create("Beta", "BR", _clock.GetUtcNow()), "stripe", "BRL");
        var unknown = Guid.NewGuid();

        // When
        var result = await Handler().HandleAsync(
            Command(Order("BRL", unknown, elsewhere.PublicId, _stripe.PublicId, _stripe.PublicId)), Token);

        // Then
        Assert.Equal(
        [
            PaymentOrderMessages.AccountUnknown(Card, "BRL", unknown),
            PaymentOrderMessages.AccountUnknown(Card, "BRL", elsewhere.PublicId),
            PaymentOrderMessages.AccountRepeated(Card, "BRL", "stripe"),
            PaymentOrderMessages.AccountLeftOut(Card, "BRL", "local")
        ], result.Errors);
        Assert.Empty(_orders.Saved);
    }

    [UnitFact]
    public async Task GivenARemovedAccount_WhenAnOwnerKeepsItInAnOrder_ThenItIsUnknown()
    {
        // Given
        await MemberAsync();
        _local.State = PaymentAccountState.Removed;

        // When
        var result = await Handler().HandleAsync(Command(Order("BRL", _stripe.PublicId, _local.PublicId)), Token);

        // Then
        Assert.Equal([PaymentOrderMessages.AccountUnknown(Card, "BRL", _local.PublicId)], result.Errors);
    }

    [UnitFact]
    public async Task GivenAnAccountConnectedMeanwhile_WhenTheOrdersAreSaved_ThenTheOwnerIsToldToReadThemAgain()
    {
        // Given
        await MemberAsync();
        _orders.Stale = true;

        // When
        var result = await Handler().HandleAsync(Command(Order("BRL", _local.PublicId, _stripe.PublicId)), Token);

        // Then
        Assert.Equal([PaymentOrderMessages.Stale], result.Errors);
    }
}
