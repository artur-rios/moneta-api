using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Query.Handlers;
using ArturRios.Moneta.Query.Input;
using ArturRios.Moneta.Shared.Messages;
using ArturRios.Moneta.Shared.Sellers;
using ArturRios.Util.Test.Attributes;
using ArturRios.Util.Test.Mock;

namespace ArturRios.Moneta.Query.Tests.Handlers;

public class PaymentOrderQueryHandlerTests
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 13, 12, 0, 0, TimeSpan.Zero);

    private readonly AsyncFakeRepository<Member, long> _members = new();
    private readonly AsyncFakeRepository<PaymentOrderEntry, long> _entries = new();
    private readonly Guid _person = Guid.NewGuid();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private ListPaymentOrdersQueryHandler Handler() =>
        new(new SellerAccess(_members, new AsyncFakeRepository<FormerMember, long>()), _entries);

    private async Task<PaymentAccount> AccountAsync(Seller seller, string company, params string[] currencies)
    {
        var account = PaymentAccount.Connect(seller, company, "v1:secret", 1, new Dictionary<string, string>(),
            [PaymentMethodKind.Card], currencies, _person, s_now);
        var existing = _entries.Query().Where(x => x.PaymentAccount.Seller == seller).ToList();

        foreach (var entry in PaymentOrders.Append(account, existing))
        {
            await _entries.CreateAsync(entry, Token);
        }

        return account;
    }

    [UnitFact]
    public async Task GivenAViewer_WhenTheyReadThePaymentOrders_ThenEachReleasedOrderListsItsActiveAccountsInOrder()
    {
        // Given
        var seller = Seller.Create("Alpha", "BR", s_now);
        await _members.CreateAsync(Member.Create(seller, _person, "Ada", "ada@example.com", MemberRole.Viewer, s_now),
            Token);
        var removed = await AccountAsync(seller, "gone", "BRL");
        removed.State = PaymentAccountState.Removed;
        await AccountAsync(seller, "local", "BRL");
        await AccountAsync(seller, "stripe", "BRL", "USD");
        await AccountAsync(Seller.Create("Beta", "BR", s_now), "elsewhere", "BRL", "USD");

        // When
        var result = await Handler().HandleAsync(new ListPaymentOrdersQuery
        {
            SellerId = seller.PublicId,
            IdentityId = _person
        }, Token);

        // Then
        Assert.True(result.Success, string.Join(", ", result.Errors));
        Assert.Equal([PaymentOrderMessages.Retrieved], result.Messages);
        Assert.Collection(result.Data!.Orders,
            order =>
            {
                Assert.Equal((PaymentMethodKind.Card, "BRL"), (order.Method, order.Currency));
                Assert.Equal(["local", "stripe"], order.Accounts.Select(x => x.Company));
            },
            order =>
            {
                Assert.Equal((PaymentMethodKind.Card, "USD"), (order.Method, order.Currency));
                Assert.Equal(["stripe"], order.Accounts.Select(x => x.Company));
            });
    }

    [UnitFact]
    public async Task GivenASellerWithoutAccounts_WhenAMemberReadsThePaymentOrders_ThenEveryReleasedOrderIsEmpty()
    {
        // Given
        var seller = Seller.Create("Alpha", "BR", s_now);
        await _members.CreateAsync(Member.Create(seller, _person, "Ada", "ada@example.com", MemberRole.Owner, s_now),
            Token);

        // When
        var result = await Handler().HandleAsync(new ListPaymentOrdersQuery
        {
            SellerId = seller.PublicId,
            IdentityId = _person
        }, Token);

        // Then
        Assert.Equal(2, result.Data!.Orders.Count);
        Assert.All(result.Data.Orders, order => Assert.Empty(order.Accounts));
    }

    [UnitFact]
    public async Task GivenSomeoneWhoIsNotAMember_WhenTheyReadThePaymentOrders_ThenTheyAreRefused()
    {
        // When
        var result = await Handler().HandleAsync(new ListPaymentOrdersQuery
        {
            SellerId = Guid.NewGuid(),
            IdentityId = _person
        }, Token);

        // Then
        Assert.False(result.Success);
        Assert.Null(result.Data);
    }
}
